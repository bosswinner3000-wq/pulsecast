using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using PulseCast.App.Capture.Camera;

namespace PulseCast.App.Capture.Phone;

internal sealed record PhoneCameraRequest(
    string Method,
    string Path,
    string? Host,
    string? Origin,
    string? Session,
    byte[] Body,
    string ClientIp,
    long Epoch = 0,
    long? CapturedMicros = null,
    int SampleRate = 0);

internal sealed record PhoneCameraResponse(int Status, string ContentType, string Body);

/// <summary>
/// Request handling for the phone camera page. The short pairing code keeps its normal
/// expiry and is exchanged once for a long random session token, so a stream can outlast
/// the code. The token expires when idle and has a fixed maximum life.
/// </summary>
internal sealed class PhoneCameraRouter
{
    internal const string PagePath = "/";
    internal const string PairPath = "/api/phone/pair";
    internal const string FramePath = "/api/phone/frame";
    internal const string AudioPath = "/api/phone/audio";
    internal const string StatusPath = "/api/phone/status";
    internal const string StopPath = "/api/phone/stop";
    internal const int MaxPairBytes = 256;
    internal static readonly TimeSpan IdleExpiry = PairingSecrets.DefaultLifetime;
    internal static readonly TimeSpan MaxSessionLife = TimeSpan.FromHours(12);
    internal static readonly TimeSpan StallAfter = TimeSpan.FromSeconds(5);

    private readonly object _gate = new();

    // Orders each state change with its hub and feed updates. Readers of State never take it.
    private readonly object _transitions = new();
    private readonly PhonePairingSession _pairing;
    private readonly PhoneCameraFeed _feed;
    private readonly CameraDeviceHub _hub;
    private readonly string _authority;
    private readonly Func<DateTimeOffset> _now;
    private readonly PairingAttemptLimiter _limiter;
    private readonly string _page = PhoneWebAppPage.RenderHtml(new PhoneWebAppPageModel(
        string.Empty, new[] { "720p", "1080p" }));

    private byte[]? _token;
    private DateTimeOffset _issued;
    private DateTimeOffset _lastSeen;
    private DateTimeOffset _lastFrame;
    private bool _streaming;
    private (int Width, int Height) _size;
    private bool _stopped;
    private bool _expiryNoted;

    public PhoneCameraRouter(
        PhonePairingSession pairing,
        PhoneCameraFeed feed,
        CameraDeviceHub hub,
        string authority,
        Func<DateTimeOffset>? utcNow = null)
    {
        _pairing = pairing;
        _feed = feed;
        _hub = hub;
        _authority = authority;
        _now = utcNow ?? (() => DateTimeOffset.UtcNow);
        _limiter = new PairingAttemptLimiter(_now);
    }

    public event Action? Changed;

    public PhonePairingState State
    {
        get { lock (_gate) { return _pairing.State; } }
    }

    public bool HasSession
    {
        get { lock (_gate) { return SessionAlive(_now()); } }
    }

    /// <summary>Body limit for a request, decided from its headers before any body is read.</summary>
    public int BodyLimit(string path, string? session)
    {
        if (path == FramePath)
        {
            lock (_gate)
            {
                return TokenMatches(session) ? PhoneCameraFeed.MaxFrameBytes : 0;
            }
        }

        if (path == AudioPath)
        {
            lock (_gate)
            {
                return TokenMatches(session) ? PhoneAvSync.MaxChunkBytes : 0;
            }
        }

        return path == PairPath ? MaxPairBytes : 0;
    }

    public PhoneCameraResponse Handle(PhoneCameraRequest request)
    {
        if (!string.Equals(request.Host, _authority, StringComparison.OrdinalIgnoreCase)
            || (request.Origin is not null
                && !string.Equals(request.Origin, "https://" + _authority, StringComparison.OrdinalIgnoreCase)))
        {
            return Text(403, "This address is not allowed.");
        }

        if (request.Method == "GET")
        {
            if (request.Path == PhoneWebAppPage.AudioWorkletPath)
            {
                return new PhoneCameraResponse(200, "text/javascript; charset=utf-8", PhoneWebAppPage.AudioWorklet);
            }

            // The page holds no secret. Browsers also fetch icons, which must not count as guesses.
            return request.Path is PagePath or "/phone"
                ? new PhoneCameraResponse(200, "text/html; charset=utf-8", _page)
                : Text(404, "Not found.");
        }

        if (request.Method != "POST" || request.Path is not (PairPath or FramePath or AudioPath or StatusPath or StopPath))
        {
            return Text(404, "Not found.");
        }

        if (_limiter.IsLockedOut(request.ClientIp))
        {
            return Text(429, "Too many tries. Wait 30 seconds and try again.");
        }

        if (request.Path == PairPath)
        {
            lock (_transitions)
            {
                return Pair(request);
            }
        }

        return Authenticated(request);
    }

    private PhoneCameraResponse Pair(PhoneCameraRequest request)
    {
        string token;
        lock (_gate)
        {
            if (_stopped || !_pairing.IsActive)
            {
                return Text(410, "This code has expired. Click Use my phone on the PC for a new one.");
            }

            if (!_pairing.Matches(Encoding.UTF8.GetString(request.Body)))
            {
                _limiter.RecordFailure(request.ClientIp);
                return Text(403, "That code is not right. Check the code on the PC.");
            }

            _limiter.RecordSuccess(request.ClientIp);
            token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            _token = Encoding.ASCII.GetBytes(token);
            _issued = _lastSeen = _now();
            _streaming = false;
            _pairing.MarkBrowserConnected("Phone browser");
        }

        _feed.DropSources();
        Changed?.Invoke();
        return Json(new { session = token, hidden = _feed.IsHidden, inUse = false, epoch = _feed.Epoch });
    }

    private PhoneCameraResponse Authenticated(PhoneCameraRequest request)
    {
        byte[] token;
        lock (_gate)
        {
            var now = _now();
            if (!TokenMatches(request.Session))
            {
                // A replaced or expired token is not a guess at the code; 256 bits cannot be guessed.
                return Text(401, "Pairing ended. Pair again with the code on the PC.");
            }

            _lastSeen = now;
            token = _token!;
        }

        if (request.Path == FramePath)
        {
            var result = _feed.Accept(request.Body, request.Epoch, out var width, out var height, request.CapturedMicros * 10);
            if (result == PhoneCameraFeed.Result.Invalid)
            {
                return Text(400, "That frame could not be read.");
            }

            if (result == PhoneCameraFeed.Result.Accepted)
            {
                NoteFrame(token, width, height);
            }
        }

        if (request.Path == AudioPath
            && (request.CapturedMicros is not { } captured
                || _feed.AcceptAudio(request.Body, request.SampleRate, captured * 10, request.Epoch)
                    == PhoneCameraFeed.Result.Invalid))
        {
            return Text(400, "That audio could not be read.");
        }

        if (request.Path == StopPath)
        {
            lock (_transitions)
            {
                StopFrames(token);
            }
        }

        return Json(new { hidden = _feed.IsHidden, inUse = _feed.IsInUse, epoch = _feed.Epoch, micMuted = _feed.IsMicrophoneMuted?.Invoke() == true });
    }

    private void StopFrames(byte[] token)
    {
        lock (_gate)
        {
            if (_stopped || !ReferenceEquals(token, _token))
            {
                return;
            }

            _streaming = false;
            _pairing.MarkBrowserConnected("Phone browser");
        }

        _feed.DropSources();
        Changed?.Invoke();
    }

    private void NoteFrame(byte[] token, int width, int height)
    {
        lock (_gate)
        {
            if (!_stopped && ReferenceEquals(token, _token) && _streaming && _size == (width, height))
            {
                _lastFrame = _now();
                return;
            }
        }

        lock (_transitions)
        {
            ChangeFeed(token, width, height);
        }
    }

    private void ChangeFeed(byte[] token, int width, int height)
    {
        bool changed;
        lock (_gate)
        {
            if (_stopped || !ReferenceEquals(token, _token))
            {
                return;
            }

            _lastFrame = _now();
            changed = !_streaming || _size != (width, height);
            if (changed)
            {
                _streaming = true;
                _size = (width, height);
                _pairing.MarkFramesArriving();
            }
        }

        if (changed)
        {
            // Raising the hub event also lets the capture pump reopen a dropped source.
            _hub.SetExtraDevice(PhoneCameraFeed.Describe(width, height));
            Changed?.Invoke();
        }
    }

    /// <summary>Notices a phone that stopped sending and a session that ran out.</summary>
    public void Tick()
    {
        lock (_transitions)
        {
            TickCore();
        }
    }

    private void TickCore()
    {
        var expired = false;
        var stalled = false;
        var codeExpired = false;
        lock (_gate)
        {
            if (_stopped)
            {
                return;
            }

            var now = _now();
            if (_token is null)
            {
                codeExpired = !_expiryNoted && !_pairing.IsActive;
                _expiryNoted |= codeExpired;
            }
            else if (!SessionAlive(now))
            {
                _token = null;
                _streaming = false;
                _pairing.MarkWaiting();
                expired = true;
            }
            else if (_streaming && now - _lastFrame >= StallAfter)
            {
                _streaming = false;
                if (_feed.IsHidden)
                {
                    _pairing.MarkBrowserConnected("Phone browser");
                }
                else
                {
                    _pairing.MarkWifiDropped();
                }

                stalled = true;
            }
        }

        if (codeExpired)
        {
            Changed?.Invoke();
        }

        if (expired || stalled)
        {
            _feed.DropSources();
            if (expired)
            {
                _hub.SetExtraDevice(null);
            }

            Changed?.Invoke();
        }
    }

    public void Stop()
    {
        lock (_transitions)
        {
            StopCore();
        }
    }

    private void StopCore()
    {
        lock (_gate)
        {
            _stopped = true;
            _token = null;
            _streaming = false;
            _pairing.Revoke();
        }

        _feed.DropSources();
        _hub.SetExtraDevice(null);
        Changed = null;
    }

    private bool SessionAlive(DateTimeOffset now) =>
        _token is not null && now - _lastSeen < IdleExpiry && now - _issued < MaxSessionLife;

    private bool TokenMatches(string? presented) =>
        presented is not null
        && SessionAlive(_now())
        && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(presented), _token);

    private static PhoneCameraResponse Json(object payload) =>
        new(200, "application/json; charset=utf-8", JsonSerializer.Serialize(payload));

    private static PhoneCameraResponse Text(int status, string body) =>
        new(status, "text/plain; charset=utf-8", body);
}

/// <summary>
/// HTTPS listener for the phone camera. It binds one local address, accepts only local
/// clients, and reuses connections so each frame does not need a new TLS handshake.
/// </summary>
internal sealed class PhoneCameraServer : IDisposable
{
    private readonly PhoneCameraRouter _router;
    private readonly X509Certificate2 _certificate;
    private readonly TcpListener _listener;
    internal const int MaxConnectionsPerClient = 8;

    private readonly Dictionary<string, int> _perClient = new();
    private readonly SemaphoreSlim _slots;
    private readonly TimeSpan _timeout;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _acceptLoop;
    private readonly Task _tickLoop;
    private int _disposed;

    public PhoneCameraServer(
        IPAddress address,
        int port,
        X509Certificate2 certificate,
        Func<int, PhoneCameraRouter> createRouter,
        int maxConnections = LocalLanHttpServer.DefaultMaxConnections,
        TimeSpan? timeout = null)
    {
        if (!IsLocal(address))
        {
            throw new ArgumentException("The phone camera only listens on a local network address.", nameof(address));
        }

        _certificate = certificate;
        _timeout = timeout ?? LocalLanHttpServer.DefaultReadTimeout;
        _slots = new SemaphoreSlim(maxConnections, maxConnections);
        _listener = new TcpListener(address, port);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _router = createRouter(Port);
        var token = _cts.Token;
        _acceptLoop = Task.Run(() => AcceptLoopAsync(token));
        _tickLoop = Task.Run(() => TickLoopAsync(token));
    }

    public int Port { get; }
    public PhoneCameraRouter Router => _router;

    /// <summary>Private, link-local, and loopback IPv4 addresses.</summary>
    internal static bool IsLocal(IPAddress address)
    {
        if (address.AddressFamily != AddressFamily.InterNetwork)
        {
            return false;
        }

        var b = address.GetAddressBytes();
        return b[0] is 10 or 127
            || (b[0] == 172 && b[1] is >= 16 and <= 31)
            || (b[0] == 192 && b[1] == 168)
            || (b[0] == 169 && b[1] == 254);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _router.Stop();
        _cts.Cancel();
        _listener.Stop();
        try { Task.WaitAll(new[] { _acceptLoop, _tickLoop }, TimeSpan.FromSeconds(2)); }
        catch (AggregateException) { }
        _certificate.Dispose();
    }

    private async Task TickLoopAsync(CancellationToken token)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        try
        {
            while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
            {
                _router.Tick();
            }
        }
        catch (OperationCanceledException) { }
    }

    private async Task AcceptLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(token).ConfigureAwait(false);
            }
            catch (SocketException) when (!token.IsCancellationRequested)
            {
                continue;
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException
                                           or SocketException or InvalidOperationException)
            {
                return;
            }

            if (client.Client.RemoteEndPoint is not IPEndPoint remote || !IsLocal(remote.Address)
                || !TryAdmit(remote.Address.ToString()))
            {
                client.Dispose();
                continue;
            }

            var clientIp = remote.Address.ToString();
            _ = Task.Run(() => HandleAsync(client, clientIp, token));
        }
    }

    // One device cannot take every slot.
    private bool TryAdmit(string clientIp)
    {
        lock (_perClient)
        {
            _perClient.TryGetValue(clientIp, out var count);
            if (count >= MaxConnectionsPerClient || !_slots.Wait(0))
            {
                return false;
            }

            _perClient[clientIp] = count + 1;
            return true;
        }
    }

    private void Release(string clientIp)
    {
        lock (_perClient)
        {
            if (--_perClient[clientIp] == 0)
            {
                _perClient.Remove(clientIp);
            }

            _slots.Release();
        }
    }

    private async Task HandleAsync(TcpClient client, string clientIp, CancellationToken token)
    {
        try
        {
            using (client)
            using (var tls = new SslStream(client.GetStream()))
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                client.NoDelay = true;
                deadline.CancelAfter(_timeout);
                await tls.AuthenticateAsServerAsync(
                    new SslServerAuthenticationOptions { ServerCertificate = _certificate },
                    deadline.Token).ConfigureAwait(false);

                var buffer = new byte[LocalLanHttpServer.MaxHeaderBytes];
                while (!token.IsCancellationRequested)
                {
                    deadline.CancelAfter(_timeout);
                    var (request, error, close) = await ReadAsync(tls, buffer, clientIp, deadline.Token)
                        .ConfigureAwait(false);
                    if (request is null && error is null)
                    {
                        return;
                    }

                    deadline.CancelAfter(Timeout.InfiniteTimeSpan);
                    var response = error ?? _router.Handle(request!);
                    // Only a paired phone keeps its connection open.
                    close |= error is not null || response.Status != 200 || request!.Method != "POST";
                    deadline.CancelAfter(_timeout);
                    await WriteAsync(tls, response, close, deadline.Token).ConfigureAwait(false);
                    if (close)
                    {
                        return;
                    }
                }
            }
        }
        catch
        {
            // Includes phones that reject the certificate. Drop quietly; never log request data.
        }
        finally
        {
            Release(clientIp);
        }
    }

    private async Task<(PhoneCameraRequest? Request, PhoneCameraResponse? Error, bool Close)> ReadAsync(
        Stream stream, byte[] buffer, string clientIp, CancellationToken token)
    {
        var filled = 0;
        var headerEnd = -1;
        while (headerEnd < 0)
        {
            if (filled == buffer.Length)
            {
                return (null, new PhoneCameraResponse(431, "text/plain", "Headers too large."), true);
            }

            var read = await stream.ReadAsync(buffer.AsMemory(filled), token).ConfigureAwait(false);
            if (read == 0)
            {
                return (null, null, true);
            }

            filled += read;
            headerEnd = buffer.AsSpan(0, filled).IndexOf("\r\n\r\n"u8);
        }

        var lines = Encoding.ASCII.GetString(buffer, 0, headerEnd).Split("\r\n");
        var first = lines[0].Split(' ');
        var bad = (PhoneCameraRequest?)null;
        var malformed = new PhoneCameraResponse(400, "text/plain", "Malformed request.");
        if (first.Length != 3)
        {
            return (bad, malformed, true);
        }

        string? host = null, origin = null, session = null;
        var length = 0;
        long epoch = -1;
        long? captured = null;
        var rate = 0;
        var close = false;
        foreach (var line in lines.Skip(1))
        {
            var colon = line.IndexOf(':');
            if (colon <= 0)
            {
                return (bad, malformed, true);
            }

            var value = line[(colon + 1)..].Trim();
            switch (line[..colon].Trim().ToLowerInvariant())
            {
                case "host": host = value; break;
                case "origin": origin = value; break;
                case "x-pulsecast-session": session = value; break;
                case "x-pulsecast-epoch":
                    if (!long.TryParse(value, System.Globalization.NumberStyles.None, null, out epoch))
                    {
                        epoch = -1;
                    }

                    break;
                case "x-pulsecast-time":
                    // Microseconds on the phone's clock; the cap keeps tick conversion in range.
                    if (long.TryParse(value, System.Globalization.NumberStyles.None, null, out var micros)
                        && micros <= 100_000_000_000_000L)
                    {
                        captured = micros;
                    }

                    break;
                case "x-pulsecast-rate":
                    if (!int.TryParse(value, System.Globalization.NumberStyles.None, null, out rate))
                    {
                        rate = 0;
                    }

                    break;
                case "connection": close = value.Equals("close", StringComparison.OrdinalIgnoreCase); break;
                case "transfer-encoding": return (bad, malformed, true);
                case "content-length":
                    if (!int.TryParse(value, System.Globalization.NumberStyles.None, null, out length))
                    {
                        return (bad, malformed, true);
                    }

                    break;
            }
        }

        var path = first[1].Split('?', 2)[0];
        if (length > _router.BodyLimit(path, session))
        {
            var status = (path == PhoneCameraRouter.FramePath && length <= PhoneCameraFeed.MaxFrameBytes)
                || (path == PhoneCameraRouter.AudioPath && length <= PhoneAvSync.MaxChunkBytes) ? 401 : 413;
            return (bad, new PhoneCameraResponse(status, "text/plain", "Request refused."), true);
        }

        var body = length == 0 ? Array.Empty<byte>() : new byte[length];
        var start = headerEnd + 4;
        var copied = Math.Min(length, filled - start);
        buffer.AsSpan(start, copied).CopyTo(body);
        if (copied < length)
        {
            await stream.ReadExactlyAsync(body.AsMemory(copied), token).ConfigureAwait(false);
        }

        return (new PhoneCameraRequest(first[0], path, host, origin, session, body, clientIp, epoch, captured, rate), null, close);
    }

    private static async Task WriteAsync(Stream stream, PhoneCameraResponse response, bool close, CancellationToken token)
    {
        var body = Encoding.UTF8.GetBytes(response.Body);
        var header = Encoding.ASCII.GetBytes(
            $"HTTP/1.1 {response.Status} {(response.Status == 200 ? "OK" : "Error")}\r\n"
            + $"Content-Type: {response.ContentType}\r\n"
            + $"Content-Length: {body.Length}\r\n"
            + "Cache-Control: no-store\r\n"
            + "X-Content-Type-Options: nosniff\r\n"
            + "X-Frame-Options: DENY\r\n"
            + "Referrer-Policy: same-origin\r\n"
            + "Content-Security-Policy: default-src 'none'; script-src 'self' 'unsafe-inline'; style-src 'unsafe-inline'; "
            + "connect-src 'self'; img-src 'self' data:; frame-ancestors 'none'; form-action 'none'\r\n"
            + $"Connection: {(close ? "close" : "keep-alive")}\r\n\r\n");
        var all = new byte[header.Length + body.Length];
        header.CopyTo(all, 0);
        body.CopyTo(all, header.Length);
        await stream.WriteAsync(all, token).ConfigureAwait(false);
        await stream.FlushAsync(token).ConfigureAwait(false);
    }
}
