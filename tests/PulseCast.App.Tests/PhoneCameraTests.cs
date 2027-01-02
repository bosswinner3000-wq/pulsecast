using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using PulseCast.App.Capture;
using PulseCast.App.Capture.Camera;
using PulseCast.App.Capture.Phone;
using PulseCast.App.Services;
using Xunit;

namespace PulseCast.App.Tests;

public sealed class PhoneCameraTests : IDisposable
{
    private const string Authority = "192.168.1.5:8788";
    private static readonly byte[] Jpeg = ReplayJpeg.EncodeBgra(ReplayJpeg.SolidBgra(64, 48, 10, 200, 30), 64, 48);

    private readonly string _dir = Directory.CreateTempSubdirectory("pulsecast-phone-").FullName;
    private readonly CameraDeviceHub _hub = new(new SimulatedCameraDeviceEnumerator(), new SimulatedCameraHotPlugWatcher());
    private readonly PhoneCameraFeed _feed = new();
    private readonly PhonePairingSession _pairing;
    private readonly PhoneCameraRouter _router;
    private DateTimeOffset _now = DateTimeOffset.UtcNow;

    public PhoneCameraTests()
    {
        _pairing = PhonePairingSession.Start("192.168.1.5", 8788, () => "ABC234", utcNow: () => _now, useHttps: true);
        _router = new PhoneCameraRouter(_pairing, _feed, _hub, Authority, () => _now);
    }

    public void Dispose()
    {
        _router.Stop();
        _hub.Dispose();
        Directory.Delete(_dir, recursive: true);
    }

    private PhoneCameraResponse Post(string path, byte[]? body = null, string? session = null, string ip = "192.168.1.9", long epoch = 0) =>
        _router.Handle(new PhoneCameraRequest("POST", path, Authority, "https://" + Authority, session, body ?? [], ip, epoch));

    private PhoneCameraResponse Pair(string code, string ip = "192.168.1.9") =>
        Post(PhoneCameraRouter.PairPath, Encoding.UTF8.GetBytes(code), ip: ip);

    private string Paired() => Field(Pair("ABC234"), "session").GetString()!;

    private static JsonElement Field(PhoneCameraResponse response, string name)
    {
        Assert.Equal(200, response.Status);
        return JsonDocument.Parse(response.Body).RootElement.GetProperty(name);
    }

    private async Task<(IVideoCaptureSource Source, BoundedSampleQueue<VideoFrameSample> Queue)> OpenAsync()
    {
        var source = _feed.Open(PhoneCameraFeed.Describe(64, 48).Modes[0]);
        var queue = new BoundedSampleQueue<VideoFrameSample>(2);
        await source.StartAsync(queue, new PrivacyGate(), new CopyAccounting(), default);
        return (source, queue);
    }

    [Fact]
    public void Certificate_IsReusedAndStoredProtected()
    {
        var ip = IPAddress.Parse("192.168.1.5");
        using var first = new LocalHttpsCertificate(_dir).LoadOrCreate(ip);
        using var again = new LocalHttpsCertificate(_dir).LoadOrCreate(ip);
        Assert.Equal(first.Thumbprint, again.Thumbprint);
        Assert.True(again.HasPrivateKey);
        Assert.True(first.NotAfter - first.NotBefore <= TimeSpan.FromDays(825));

        var stored = File.ReadAllBytes(Path.Combine(_dir, LocalHttpsCertificate.FileName));
        Assert.ThrowsAny<CryptographicException>(() => X509CertificateLoader.LoadPkcs12(stored, null));
        var plain = ProtectedData.Unprotect(stored, null, DataProtectionScope.CurrentUser);
        using var loaded = X509CertificateLoader.LoadPkcs12(plain, null);
        Assert.Equal(first.Thumbprint, loaded.Thumbprint);

        using var moved = new LocalHttpsCertificate(_dir).LoadOrCreate(IPAddress.Parse("10.0.0.7"));
        Assert.NotEqual(first.Thumbprint, moved.Thumbprint);
    }

    [Fact]
    public void Certificate_IsNeverWrittenWhenProtectionFails()
    {
        using var cert = new LocalHttpsCertificate(_dir, new BrokenProtector()).LoadOrCreate(IPAddress.Loopback);
        Assert.True(cert.HasPrivateKey);
        Assert.Empty(Directory.GetFiles(_dir));
    }

    [Theory]
    [InlineData("192.168.0.2", true)]
    [InlineData("10.1.2.3", true)]
    [InlineData("172.16.0.1", true)]
    [InlineData("172.32.0.1", false)]
    [InlineData("8.8.8.8", false)]
    [InlineData("0.0.0.0", false)]
    public void OnlyLocalAddressesAreAllowed(string address, bool allowed) =>
        Assert.Equal(allowed, PhoneCameraServer.IsLocal(IPAddress.Parse(address)));

    [Fact]
    public void Server_RefusesPublicOrAnyBind()
    {
        using var cert = new LocalHttpsCertificate(_dir).LoadOrCreate(IPAddress.Loopback);
        Assert.Throws<ArgumentException>(() => new PhoneCameraServer(IPAddress.Any, 0, cert, _ => _router));
    }

    [Fact]
    public void Router_ChecksHostAndOrigin_AndPageHoldsNoCode()
    {
        var page = _router.Handle(new PhoneCameraRequest("GET", "/", Authority, null, null, [], "192.168.1.9"));
        Assert.Equal(200, page.Status);
        Assert.DoesNotContain("ABC234", page.Body);
        Assert.Contains("<h1><svg", page.Body);
        Assert.Contains("class=\"brand-mark\"", page.Body);
        Assert.Contains("<link rel=\"icon\" type=\"image/png\"", page.Body);
        Assert.Equal(403, _router.Handle(new PhoneCameraRequest("GET", "/", "evil.test", null, null, [], "x")).Status);
        Assert.Equal(403, _router.Handle(new PhoneCameraRequest("POST", PhoneCameraRouter.PairPath, Authority, "https://evil.test", null, [], "x")).Status);
        for (var i = 0; i < 10; i++)
        {
            Assert.Equal(404, _router.Handle(new PhoneCameraRequest("GET", "/favicon.ico", Authority, null, null, [], "192.168.1.9")).Status);
        }

        Paired();
    }

    [Fact]
    public void Router_LocksOutGuessingClientOnly()
    {
        for (var i = 0; i < PairingSecrets.MaxFailedAttempts; i++)
        {
            Assert.Equal(403, Pair("WRONG1", "192.168.1.66").Status);
        }

        Assert.Equal(429, Pair("ABC234", "192.168.1.66").Status);
        Paired();
    }

    [Fact]
    public void Router_CodeExpires_SessionOutlivesIt_ThenExpires()
    {
        var session = Paired();
        for (var i = 0; i < 3; i++)
        {
            _now += TimeSpan.FromMinutes(20);
            Assert.Equal(200, Post(PhoneCameraRouter.StatusPath, session: session).Status);
        }

        Assert.Equal(410, Pair("ABC234").Status);
        _now += PhoneCameraRouter.IdleExpiry;
        Assert.Equal(401, Post(PhoneCameraRouter.StatusPath, session: session).Status);
        _router.Tick();
        Assert.False(_router.HasSession);
    }

    [Fact]
    public void Router_SessionHasMaximumLife()
    {
        var session = Paired();
        for (var t = TimeSpan.Zero; t < PhoneCameraRouter.MaxSessionLife; t += TimeSpan.FromMinutes(20))
        {
            _now += TimeSpan.FromMinutes(20);
            Post(PhoneCameraRouter.StatusPath, session: session);
        }

        Assert.Equal(401, Post(PhoneCameraRouter.StatusPath, session: session).Status);
    }

    [Fact]
    public async Task Frames_NeedSession_ReachSource_AndRecoverAfterDrop()
    {
        Assert.Equal(0, _router.BodyLimit(PhoneCameraRouter.FramePath, null));
        Assert.Equal(401, Post(PhoneCameraRouter.FramePath, Jpeg, "nope").Status);

        var session = Paired();
        var (source, queue) = await OpenAsync();
        Assert.Equal(400, Post(PhoneCameraRouter.FramePath, [1, 2, 3, 4], session).Status);
        Assert.True(Field(Post(PhoneCameraRouter.FramePath, Jpeg, session), "inUse").GetBoolean());
        Assert.Equal(CameraDeviceKind.Phone, _hub.FindById(PhoneCameraFeed.DeviceId)!.Kind);
        _hub.Refresh();
        Assert.NotNull(_hub.FindById(PhoneCameraFeed.DeviceId));

        Assert.True(queue.TryDequeue(out var frame));
        Assert.Equal((64, 48), (frame!.Width, frame.Height));
        Assert.InRange(frame.Bgra[1], 180, 220);

        var closed = false;
        source.SourceClosed += () => closed = true;
        _now += PhoneCameraRouter.StallAfter;
        _router.Tick();
        Assert.True(closed);
        Assert.Equal(PhonePairingState.Reconnecting, _router.State);

        var refreshed = false;
        _hub.Changed += () => refreshed = true;
        Assert.Equal(200, Post(PhoneCameraRouter.FramePath, Jpeg, session).Status);
        Assert.True(refreshed);
        Assert.Equal(PhonePairingState.Connected, _router.State);

        (source, _) = await OpenAsync();
        Assert.Equal(200, Post(PhoneCameraRouter.StopPath, session: session).Status);
        Assert.True(source.IsClosed);
        _now += PhoneCameraRouter.StallAfter;
        _router.Tick();
        Assert.Equal(PhonePairingState.Connected, _router.State);
    }

    [Fact]
    public void OversizedJpeg_IsRefusedFromHeader()
    {
        byte[] header = [0xFF, 0xD8, 0xFF, 0xC0, 0, 17, 8, 0x40, 0, 0x40, 0, 3, 0, 0];
        Assert.False(PhoneCameraFeed.TryReadJpegSize(header, out _, out _));
        Assert.True(PhoneCameraFeed.TryReadJpegSize(Jpeg, out var w, out var h));
        Assert.Equal((64, 48), (w, h));
    }

    [Fact]
    public async Task Hidden_FlushesAndRefusesFrames()
    {
        var session = Paired();
        var (_, queue) = await OpenAsync();
        Post(PhoneCameraRouter.FramePath, Jpeg, session);
        Assert.Equal(1, queue.Count);

        _feed.Hide();
        Assert.Equal(0, queue.Count);
        Assert.True(Field(Post(PhoneCameraRouter.FramePath, Jpeg, session), "hidden").GetBoolean());
        Assert.Equal(0, queue.Count);

        _feed.Resume();
        // A phone that missed the Hide keeps sending under its old start.
        var epoch = Field(Post(PhoneCameraRouter.FramePath, Jpeg, session), "epoch").GetInt64();
        Assert.Equal(0, queue.Count);
        Assert.Equal(1, epoch);

        Post(PhoneCameraRouter.FramePath, Jpeg, session, epoch: epoch);
        Assert.Equal(1, queue.Count);
    }

    [Fact]
    public void Tick_ReportsUnusedCodeExpiryOnce()
    {
        var raised = 0;
        _router.Changed += () => raised++;
        _router.Tick();
        Assert.Equal(0, raised);
        _now += PairingSecrets.DefaultLifetime;
        _router.Tick();
        _router.Tick();
        Assert.Equal(1, raised);
    }

    [Fact]
    public async Task EndToEnd_HttpsFramesReachLayer_AndPrivacyBlanks()
    {
        await using var service = new StreamService(_ => throw new InvalidOperationException("No FFmpeg."), _hub);
        var host = service.PhoneCamera = new PhoneCameraHost(
            service.PhoneCamera.Feed, _hub, new LocalHttpsCertificate(_dir), () => IPAddress.Loopback, port: 0);
        var controller = new CameraLayoutController(service);

        var view = controller.UseMyPhone(_ => { });
        var code = host.Pairing!.PairingCode;
        Assert.Contains(code, view.PairingText);
        Assert.DoesNotContain(code, view.Activity);
        Assert.EndsWith("/#code=" + code, controller.PhoneQrKey);
        using (var png = new MemoryStream(controller.CreatePhoneQrPng()!))
        using (var qr = new System.Drawing.Bitmap(png))
        {
            Assert.Equal(qr.Width, qr.Height);
            Assert.True(qr.Width >= 200);
        }

        using var cert = new LocalHttpsCertificate(_dir).LoadOrCreate(IPAddress.Loopback);
        using var handler = new HttpClientHandler
        {
            ServerCertificateCustomValidationCallback = (_, c, _, _) => c?.Thumbprint == cert.Thumbprint
        };
        using var http = new HttpClient(handler) { BaseAddress = new Uri(new Uri(host.Pairing.PairingUrl).GetLeftPart(UriPartial.Authority)) };
        Assert.Contains("Start camera", await http.GetStringAsync("/"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.PostAsync(PhoneCameraRouter.FramePath, new ByteArrayContent(Jpeg))).StatusCode);

        var paired = await (await http.PostAsync(PhoneCameraRouter.PairPath, new StringContent(code))).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Null(controller.CreatePhoneQrPng());
        http.DefaultRequestHeaders.Add("X-PulseCast-Session", paired.GetProperty("session").GetString());
        http.DefaultRequestHeaders.Add("X-PulseCast-Epoch", "0");
        (await http.PostAsync(PhoneCameraRouter.FramePath, new ByteArrayContent(Jpeg))).EnsureSuccessStatusCode();

        var choices = controller.ListDevices(new CameraDeviceItem(null, "(none)"));
        Assert.Equal(PhoneCameraFeed.DeviceId, choices.Items[choices.SelectedIndex].Id);
        controller.RefreshPhoneBindings();
        var layer = Assert.Single(service.Layers.Layers, l => l.Kind == PreviewLayerKind.PhoneStub);
        Assert.Equal(PhoneCameraFeed.DeviceId, layer.BoundDeviceId);

        var gate = new PrivacyGate();
        await service.CameraFrames.StartAsync(gate, new CopyAccounting());
        for (var i = 0; i < 100 && !layer.HasLiveCapture; i++)
        {
            (await http.PostAsync(PhoneCameraRouter.FramePath, new ByteArrayContent(Jpeg))).EnsureSuccessStatusCode();
            await Task.Delay(50);
        }

        Assert.True(layer.HasLiveCapture);

        service.PrivacyOff();
        gate.PrivacyOff();
        var hidden = await (await http.PostAsync(PhoneCameraRouter.FramePath, new ByteArrayContent(Jpeg))).Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(hidden.GetProperty("hidden").GetBoolean());
        Assert.False(layer.HasLiveCapture);
        Assert.Contains("hidden", controller.DescribePhone());
        service.PrivacyOffForStop();
        Assert.True(host.Feed.IsHidden);
        service.ReleasePrivacyCover();
        Assert.False(host.Feed.IsHidden);

        controller.UseMyPhone(_ => { });
        Assert.False(host.IsRunning);
        Assert.Null(_hub.FindById(PhoneCameraFeed.DeviceId));
    }

    [Fact]
    public async Task Server_FreesSlotsWhenConnectionsClose()
    {
        var cert = new LocalHttpsCertificate(_dir).LoadOrCreate(IPAddress.Loopback);
        var thumbprint = cert.Thumbprint;
        using var server = new PhoneCameraServer(IPAddress.Loopback, 0, cert, _ => _router, maxConnections: 2);
        using var handler = new HttpClientHandler
        {
            ServerCertificateCustomValidationCallback = (_, c, _, _) => c?.Thumbprint == thumbprint
        };
        using var http = new HttpClient(handler);
        for (var i = 0; i < PhoneCameraServer.MaxConnectionsPerClient + 4; i++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"https://127.0.0.1:{server.Port}/");
            request.Headers.Host = Authority;
            using var response = await http.SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.True(response.Headers.ConnectionClose);
            await Task.Delay(20);
        }
    }

    [Fact]
    public async Task Server_DropsStalledAndExcessConnections()
    {
        var cert = new LocalHttpsCertificate(_dir).LoadOrCreate(IPAddress.Loopback);
        using var server = new PhoneCameraServer(
            IPAddress.Loopback, 0, cert, _ => _router, maxConnections: 1, timeout: TimeSpan.FromSeconds(1));
        using var first = new TcpClient();
        await first.ConnectAsync(IPAddress.Loopback, server.Port);
        using var second = new TcpClient();
        await second.ConnectAsync(IPAddress.Loopback, server.Port);

        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        foreach (var client in new[] { second, first })
        {
            try
            {
                Assert.Equal(0, await client.GetStream().ReadAsync(new byte[1], limit.Token));
            }
            catch (IOException)
            {
                // Reset by the server.
            }
        }
    }

    private sealed class BrokenProtector : ISecretProtector
    {
        public byte[] Protect(byte[] plaintext) => throw new CryptographicException();
        public byte[] Unprotect(byte[] protectedBytes) => throw new CryptographicException();
    }
}
