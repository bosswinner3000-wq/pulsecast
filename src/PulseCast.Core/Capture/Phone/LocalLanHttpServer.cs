using System.Net;
using System.Net.Sockets;
using System.Text;

namespace PulseCast.App.Capture.Phone;

/// <summary>
/// Opt-in local HTTP listener for the phone camera page and PulseCast Remote.
/// Off until Start. Stop closes the socket and joins the accept loop.
/// The browser phone camera has its own HTTPS listener, <see cref="PhoneCameraServer"/>.
/// </summary>
public sealed class LocalLanHttpServer : IDisposable
{
    public const int DefaultPort = 8787;
    public const int MaxHeaderBytes = 8 * 1024;
    public const int DefaultMaxConnections = 16;
    public const int MaxConnectionsPerClient = PhoneCameraServer.MaxConnectionsPerClient;
    public static readonly TimeSpan DefaultReadTimeout = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan ShutdownWriteGrace = TimeSpan.FromSeconds(1);

    private readonly object _gate = new();
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _acceptLoop;
    private LocalLanControlRouter? _router;
    private SemaphoreSlim? _connectionSlots;
    private bool _disposed;

    public bool IsRunning { get; private set; }
    public int Port { get; private set; }
    public string BindAddress { get; private set; } = "127.0.0.1";
    public int MaxConnections { get; private set; } = DefaultMaxConnections;

    internal int ActiveConnections => _connectionSlots is { } slots ? MaxConnections - slots.CurrentCount : 0;

    public void Start(
        LocalLanControlRouter router,
        string bindAddress,
        int port,
        int maxConnections = DefaultMaxConnections,
        TimeSpan? readTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(router);
        ObjectDisposedException.ThrowIf(_disposed, this);

        lock (_gate)
        {
            if (IsRunning)
            {
                return;
            }

            if (!IPAddress.TryParse(bindAddress, out var ip))
            {
                ip = IPAddress.Loopback;
                bindAddress = "127.0.0.1";
            }

            if (!PhoneCameraServer.IsLocal(ip))
            {
                throw new ArgumentException("Remote only listens on a local network address.", nameof(bindAddress));
            }

            var timeout = readTimeout ?? DefaultReadTimeout;
            if (timeout <= TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(readTimeout));
            }

            var listener = new TcpListener(ip, port);
            listener.Start();
            _listener = listener;
            _router = router;
            _cts = new CancellationTokenSource();
            MaxConnections = Math.Max(1, maxConnections);
            var slots = new SemaphoreSlim(MaxConnections, MaxConnections);
            _connectionSlots = slots;
            Port = ((IPEndPoint)listener.LocalEndpoint).Port;
            BindAddress = bindAddress;
            IsRunning = true;
            var token = _cts.Token;
            _acceptLoop = Task.Run(() => AcceptLoopAsync(slots, timeout, token));
        }
    }

    public void Stop()
    {
        TcpListener? listener;
        CancellationTokenSource? cts;
        Task? loop;
        lock (_gate)
        {
            if (!IsRunning && _listener is null)
            {
                return;
            }

            listener = _listener;
            cts = _cts;
            loop = _acceptLoop;
            _listener = null;
            _cts = null;
            _acceptLoop = null;
            _router = null;
            _connectionSlots = null;
            IsRunning = false;
        }

        try { cts?.Cancel(); } catch { /* ignore */ }
        try { listener?.Stop(); } catch { /* ignore */ }
        try { loop?.Wait(TimeSpan.FromSeconds(2)); } catch { /* ignore */ }
        try { cts?.Dispose(); } catch { /* ignore */ }
        // In-flight handlers may still release their permit, so the semaphore is left to GC.
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        Stop();
        _disposed = true;
    }

    private async Task AcceptLoopAsync(SemaphoreSlim slots, TimeSpan readTimeout, CancellationToken cancellationToken)
    {
        var perClient = new Dictionary<string, int>();
        while (!cancellationToken.IsCancellationRequested)
        {
            TcpClient? client = null;
            try
            {
                var listener = _listener;
                if (listener is null)
                {
                    return;
                }

                client = await listener.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
                var clientIp = (client.Client.RemoteEndPoint as IPEndPoint)?.Address;
                if (cancellationToken.IsCancellationRequested || clientIp is null
                    || !PhoneCameraServer.IsLocal(clientIp) || !TryAdmit(perClient, slots, clientIp.ToString()))
                {
                    client.Dispose();
                    client = null;
                    continue;
                }

                var accepted = client;
                client = null;
                // No token here: the handler must always run so it releases its permit.
                _ = Task.Run(() => HandleClientAsync(accepted, () => Release(perClient, slots, clientIp.ToString()), readTimeout, cancellationToken));
            }
            catch (OperationCanceledException)
            {
                client?.Dispose();
                return;
            }
            catch (ObjectDisposedException)
            {
                client?.Dispose();
                return;
            }
            catch (Exception ex) when (ex is SocketException or InvalidOperationException)
            {
                client?.Dispose();
                if (cancellationToken.IsCancellationRequested)
                {
                    return;
                }
            }
        }
    }

    // One device cannot take every slot.
    private static bool TryAdmit(Dictionary<string, int> perClient, SemaphoreSlim slots, string clientIp)
    {
        lock (perClient)
        {
            perClient.TryGetValue(clientIp, out var count);
            if (count >= MaxConnectionsPerClient || !slots.Wait(0))
            {
                return false;
            }

            perClient[clientIp] = count + 1;
            return true;
        }
    }

    private static void Release(Dictionary<string, int> perClient, SemaphoreSlim slots, string clientIp)
    {
        lock (perClient)
        {
            if (--perClient[clientIp] == 0)
            {
                perClient.Remove(clientIp);
            }

            slots.Release();
        }
    }

    private async Task HandleClientAsync(
        TcpClient client,
        Action release,
        TimeSpan readTimeout,
        CancellationToken cancellationToken)
    {
        try
        {
            using (client)
            {
                using var readCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                readCts.CancelAfter(readTimeout);
                await using var stream = client.GetStream();
                var clientIp = (client.Client.RemoteEndPoint as IPEndPoint)?.Address.ToString();
                var request = await ReadRequestAsync(stream, clientIp, readCts.Token).ConfigureAwait(false);
                LocalLanResponse response;
                if (request is null)
                {
                    response = new LocalLanResponse(400, "text/plain; charset=utf-8", "Malformed request.");
                }
                else
                {
                    var router = _router;
                    response = router is null
                        ? new LocalLanResponse(503, "text/plain; charset=utf-8", "Remote is stopped.")
                        : router.Handle(request);
                }

                // Not cancelled outright on shutdown, so a request released by Stop can still
                // get its 503. Shutdown only shortens the remaining write time.
                using var writeCts = new CancellationTokenSource(DefaultReadTimeout);
                using var shutdownGrace = cancellationToken.Register(() =>
                {
                    try { writeCts.CancelAfter(ShutdownWriteGrace); }
                    catch (ObjectDisposedException) { /* write already finished */ }
                });
                await WriteResponseAsync(stream, response, writeCts.Token).ConfigureAwait(false);
            }
        }
        catch
        {
            // Drop the connection; do not leak pairing codes or exception text.
        }
        finally
        {
            release();
        }
    }

    private static async Task<LocalLanRequest?> ReadRequestAsync(
        NetworkStream stream,
        string? clientIp,
        CancellationToken cancellationToken)
    {
        var buffer = new byte[MaxHeaderBytes + LocalLanControlRouter.MaxBodyBytes];
        var filled = 0;
        var headerEnd = -1;
        while (filled < MaxHeaderBytes)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(filled, MaxHeaderBytes - filled), cancellationToken)
                .ConfigureAwait(false);
            if (read <= 0)
            {
                return null;
            }

            filled += read;
            headerEnd = IndexOfHeaderEnd(buffer, filled);
            if (headerEnd >= 0)
            {
                break;
            }
        }

        if (headerEnd < 0)
        {
            return new LocalLanRequest("GET", "/", null, null, BodyByteCount: MaxHeaderBytes + 1, ClientIp: clientIp);
        }

        var headerText = Encoding.ASCII.GetString(buffer, 0, headerEnd);
        var lines = headerText.Split("\r\n", StringSplitOptions.None);
        if (lines.Length == 0)
        {
            return null;
        }

        var requestLine = lines[0].Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
        if (requestLine.Length < 2)
        {
            return null;
        }

        var method = requestLine[0];
        var target = requestLine[1];
        var q = target.IndexOf('?', StringComparison.Ordinal);
        var path = q >= 0 ? target[..q] : target;
        var query = q >= 0 ? target[(q + 1)..] : null;

        string? host = null;
        string? origin = null;
        var contentLength = 0;
        for (var i = 1; i < lines.Length; i++)
        {
            var line = lines[i];
            var colon = line.IndexOf(':');
            if (colon <= 0)
            {
                continue;
            }

            var name = line[..colon].Trim();
            var value = line[(colon + 1)..].Trim();
            if (name.Equals("Host", StringComparison.OrdinalIgnoreCase))
            {
                host = value;
            }
            else if (name.Equals("Origin", StringComparison.OrdinalIgnoreCase))
            {
                origin = value;
            }
            else if (name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase)
                     && int.TryParse(value, out var parsed))
            {
                contentLength = parsed;
            }
        }

        if (contentLength < 0 || contentLength > LocalLanControlRouter.MaxBodyBytes)
        {
            return new LocalLanRequest(
                method,
                path,
                query,
                Body: null,
                host,
                origin,
                BodyByteCount: Math.Max(contentLength, LocalLanControlRouter.MaxBodyBytes + 1),
                ClientIp: clientIp);
        }

        var bodyStart = headerEnd + 4;
        var already = Math.Max(0, filled - bodyStart);
        var bodyBytes = new byte[contentLength];
        var copied = Math.Min(already, contentLength);
        if (copied > 0)
        {
            Buffer.BlockCopy(buffer, bodyStart, bodyBytes, 0, copied);
        }

        while (copied < contentLength)
        {
            var read = await stream.ReadAsync(bodyBytes.AsMemory(copied, contentLength - copied), cancellationToken)
                .ConfigureAwait(false);
            if (read <= 0)
            {
                break;
            }

            copied += read;
        }

        var body = contentLength == 0 ? null : Encoding.UTF8.GetString(bodyBytes, 0, copied);
        return new LocalLanRequest(method, path, query, body, host, origin, contentLength, clientIp);
    }

    private static int IndexOfHeaderEnd(byte[] buffer, int length)
    {
        for (var i = 0; i + 3 < length; i++)
        {
            if (buffer[i] == '\r' && buffer[i + 1] == '\n' && buffer[i + 2] == '\r' && buffer[i + 3] == '\n')
            {
                return i;
            }
        }

        return -1;
    }

    private static async Task WriteResponseAsync(
        NetworkStream stream,
        LocalLanResponse response,
        CancellationToken cancellationToken)
    {
        var bodyBytes = Encoding.UTF8.GetBytes(response.BodyText ?? string.Empty);
        var header =
            $"HTTP/1.1 {response.StatusCode} {Reason(response.StatusCode)}\r\n"
            + $"Content-Type: {response.ContentType}\r\n"
            + $"Content-Length: {bodyBytes.Length}\r\n"
            + "Cache-Control: no-store\r\n"
            + "X-Content-Type-Options: nosniff\r\n"
            + "Connection: close\r\n"
            + "\r\n";
        var headerBytes = Encoding.ASCII.GetBytes(header);
        await stream.WriteAsync(headerBytes, cancellationToken).ConfigureAwait(false);
        await stream.WriteAsync(bodyBytes, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    private static string Reason(int status) => status switch
    {
        200 => "OK",
        202 => "Accepted",
        400 => "Bad Request",
        403 => "Forbidden",
        404 => "Not Found",
        413 => "Payload Too Large",
        429 => "Too Many Requests",
        503 => "Service Unavailable",
        _ => "OK"
    };
}
