using System.Net;
using System.Net.Sockets;
using System.Text;

namespace PulseCast.App.Capture.Phone;

/// <summary>
/// Opt-in local HTTP listener for the phone camera page and PulseCast Remote.
/// Off until Start. Stop closes the socket and joins the accept loop.
/// Trusted local HTTPS soak stays deferred.
/// </summary>
public sealed class LocalLanHttpServer : IDisposable
{
    public const int DefaultPort = 8787;
    public const int MaxHeaderBytes = 8 * 1024;

    private readonly object _gate = new();
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _acceptLoop;
    private LocalLanControlRouter? _router;
    private bool _disposed;

    public bool IsRunning { get; private set; }
    public int Port { get; private set; }
    public string BindAddress { get; private set; } = "127.0.0.1";

    public void Start(LocalLanControlRouter router, string bindAddress, int port)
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

            var listener = new TcpListener(ip, port);
            listener.Start();
            _listener = listener;
            _router = router;
            _cts = new CancellationTokenSource();
            Port = ((IPEndPoint)listener.LocalEndpoint).Port;
            BindAddress = bindAddress;
            IsRunning = true;
            _acceptLoop = Task.Run(() => AcceptLoopAsync(_cts.Token));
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
            IsRunning = false;
        }

        try { cts?.Cancel(); } catch { /* ignore */ }
        try { listener?.Stop(); } catch { /* ignore */ }
        try { loop?.Wait(TimeSpan.FromSeconds(2)); } catch { /* ignore */ }
        try { cts?.Dispose(); } catch { /* ignore */ }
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

    private async Task AcceptLoopAsync(CancellationToken cancellationToken)
    {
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
                _ = Task.Run(() => HandleClientAsync(client, cancellationToken), cancellationToken);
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
            catch (SocketException)
            {
                client?.Dispose();
                if (cancellationToken.IsCancellationRequested)
                {
                    return;
                }
            }
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken cancellationToken)
    {
        using (client)
        {
            try
            {
                client.ReceiveTimeout = 5000;
                client.SendTimeout = 5000;
                await using var stream = client.GetStream();
                var request = await ReadRequestAsync(stream, cancellationToken).ConfigureAwait(false);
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

                await WriteResponseAsync(stream, response, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                // Drop the connection; do not leak pairing codes or exception text.
            }
        }
    }

    private static async Task<LocalLanRequest?> ReadRequestAsync(NetworkStream stream, CancellationToken cancellationToken)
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
            return new LocalLanRequest("GET", "/", null, null, BodyByteCount: MaxHeaderBytes + 1);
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
            return new LocalLanRequest(method, path, query, Body: null, host, origin, BodyByteCount: Math.Max(contentLength, LocalLanControlRouter.MaxBodyBytes + 1));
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
        return new LocalLanRequest(method, path, query, body, host, origin, contentLength);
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
        400 => "Bad Request",
        403 => "Forbidden",
        404 => "Not Found",
        413 => "Payload Too Large",
        429 => "Too Many Requests",
        503 => "Service Unavailable",
        _ => "OK"
    };
}
