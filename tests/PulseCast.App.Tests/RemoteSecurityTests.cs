using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using PulseCast.App.Capture;
using PulseCast.App.Capture.Phone;
using PulseCast.App.Services;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Milestone 5.4 security: pairing crypto, auth, rate limits, and listener lifecycle.</summary>
public class RemoteSecurityTests
{
    [Fact]
    public void GeneratePairingCode_UsesAlphabet_AndIsNotHardCoded()
    {
        var codes = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < 20; i++)
        {
            var code = PairingSecrets.GenerateCode();
            Assert.Equal(PairingSecrets.CodeLength, code.Length);
            Assert.All(code, ch => Assert.Contains(ch, PairingSecrets.Alphabet));
            codes.Add(code);
        }

        Assert.True(codes.Count > 1, "Pairing codes must not be a single hard-coded value.");
        Assert.DoesNotContain("000000", codes);
        Assert.DoesNotContain("123456", codes);
    }

    [Fact]
    public void CodesEqual_AcceptsMatch_AndRejectsMismatch_WithoutOrdinalShortcut()
    {
        Assert.True(PairingSecrets.CodesEqual("ab12cd", "AB12CD"));
        Assert.False(PairingSecrets.CodesEqual("AB12CD", "AB12CE"));
        Assert.False(PairingSecrets.CodesEqual(null, "AB12CD"));
        Assert.False(PairingSecrets.CodesEqual("", "AB12CD"));
    }

    [Fact]
    public void PairingSession_ExpiresAndRevokes()
    {
        var now = new DateTimeOffset(2026, 12, 26, 12, 0, 0, TimeSpan.Zero);
        var session = PhonePairingSession.Start(
            "127.0.0.1",
            8787,
            () => "TIME01",
            lifetime: TimeSpan.FromMinutes(5),
            utcNow: () => now);

        Assert.True(session.IsActive);
        Assert.True(session.Matches("TIME01"));

        now = now.AddMinutes(6);
        Assert.True(session.IsExpired);
        Assert.False(session.Matches("TIME01"));

        var live = PhonePairingSession.Start("127.0.0.1", 8787, () => "REVOK1");
        live.Revoke();
        Assert.True(live.IsRevoked);
        Assert.False(live.Matches("REVOK1"));
    }

    [Fact]
    public void Router_RejectsMissingCode_PathTraversal_OversizedBody_AndBadJson()
    {
        var router = CreateRouter("SAFE01");

        Assert.Equal(403, router.Handle(new LocalLanRequest("GET", "/api/remote/status", null, null, Host: "127.0.0.1")).StatusCode);
        Assert.Equal(400, router.Handle(new LocalLanRequest("GET", "/../secret", "code=SAFE01", null, Host: "127.0.0.1")).StatusCode);
        Assert.Equal(413, router.Handle(new LocalLanRequest(
            "POST",
            "/api/remote/command",
            "code=SAFE01",
            Body: new string('x', LocalLanControlRouter.MaxBodyBytes + 1), Host: "127.0.0.1")).StatusCode);
        Assert.Equal(400, router.Handle(new LocalLanRequest(
            "POST",
            "/api/remote/command",
            "code=SAFE01",
            Body: "{not-json", Host: "127.0.0.1")).StatusCode);
        Assert.Equal(200, router.Handle(new LocalLanRequest("GET", "/health", null, null, Host: "127.0.0.1")).StatusCode);
    }

    [Fact]
    public void Router_RateLimitsFailedPairingAttempts()
    {
        var limiter = new PairingAttemptLimiter();
        var pairing = PhonePairingSession.Start("127.0.0.1", 8787, () => "LIMIT1");
        var router = new LocalLanControlRouter(
            pairing,
            CreateSurface(),
            "p",
            "r",
            limiter);

        for (var i = 0; i < PairingSecrets.MaxFailedAttempts; i++)
        {
            Assert.Equal(403, router.Handle(new LocalLanRequest("GET", "/remote", "code=WRONG1", null, Host: "127.0.0.1")).StatusCode);
        }

        Assert.Equal(429, router.Handle(new LocalLanRequest("GET", "/remote", "code=LIMIT1", null, Host: "127.0.0.1")).StatusCode);
    }

    [Fact]
    public void Router_LocksOutOnlyTheFailingClientIp()
    {
        var router = CreateRouter("PERIP1");
        for (var i = 0; i < PairingSecrets.MaxFailedAttempts; i++)
        {
            Assert.Equal(403, router.Handle(StatusRequest("WRONG1", "192.168.1.50")).StatusCode);
        }

        Assert.Equal(429, router.Handle(StatusRequest("PERIP1", "192.168.1.50")).StatusCode);
        Assert.Equal(200, router.Handle(StatusRequest("PERIP1", "192.168.1.60")).StatusCode);
    }

    [Fact]
    public void Router_ValidPolls_DoNotClearFailedAttempts()
    {
        var router = CreateRouter("POLL01");
        for (var i = 0; i < PairingSecrets.MaxFailedAttempts; i++)
        {
            Assert.Equal(403, router.Handle(StatusRequest("WRONG1", "192.168.1.50")).StatusCode);
            if (i < PairingSecrets.MaxFailedAttempts - 1)
            {
                Assert.Equal(200, router.Handle(StatusRequest("POLL01", "192.168.1.60")).StatusCode);
                Assert.Equal(200, router.Handle(StatusRequest("POLL01", "192.168.1.50")).StatusCode);
            }
        }

        Assert.Equal(429, router.Handle(StatusRequest("WRONG1", "192.168.1.50")).StatusCode);
    }

    [Fact]
    public void PairingLimiter_ExpiresFailuresAfterWindow_AndBoundsTrackedClients()
    {
        var now = new DateTimeOffset(2026, 12, 27, 12, 0, 0, TimeSpan.Zero);
        var limiter = new PairingAttemptLimiter(() => now);

        for (var i = 0; i < PairingSecrets.MaxFailedAttempts - 1; i++)
        {
            limiter.RecordFailure("10.0.0.1");
        }

        now += PairingSecrets.FailureWindow;
        limiter.RecordFailure("10.0.0.1");
        Assert.False(limiter.IsLockedOut("10.0.0.1"));

        for (var i = 0; i < PairingSecrets.MaxFailedAttempts; i++)
        {
            limiter.RecordFailure("10.0.0.2");
        }

        Assert.True(limiter.IsLockedOut("10.0.0.2"));
        now += PairingSecrets.LockoutDuration;
        Assert.False(limiter.IsLockedOut("10.0.0.2"));

        for (var i = 0; i < PairingAttemptLimiter.MaxTrackedClients + 20; i++)
        {
            now += TimeSpan.FromMilliseconds(1);
            limiter.RecordFailure($"10.1.{i / 256}.{i % 256}");
        }

        Assert.Equal(PairingAttemptLimiter.MaxTrackedClients, limiter.TrackedClientCount);
    }

    [Fact]
    public void PairingLimiter_KeepsActiveLockouts_WhenTableIsFull()
    {
        var now = new DateTimeOffset(2026, 12, 27, 12, 0, 0, TimeSpan.Zero);
        var limiter = new PairingAttemptLimiter(() => now);
        for (var i = 0; i < PairingSecrets.MaxFailedAttempts; i++)
        {
            limiter.RecordFailure("10.0.0.1");
        }

        for (var i = 0; i < PairingAttemptLimiter.MaxTrackedClients + 20; i++)
        {
            now += TimeSpan.FromMilliseconds(1);
            limiter.RecordFailure($"10.1.{i / 256}.{i % 256}");
        }

        Assert.True(limiter.IsLockedOut("10.0.0.1"));
        Assert.Equal(PairingAttemptLimiter.MaxTrackedClients, limiter.TrackedClientCount);

        var full = new PairingAttemptLimiter(() => now);
        for (var i = 0; i < PairingAttemptLimiter.MaxTrackedClients; i++)
        {
            for (var j = 0; j < PairingSecrets.MaxFailedAttempts; j++)
            {
                full.RecordFailure($"10.2.{i / 256}.{i % 256}");
            }
        }

        Assert.False(full.IsLockedOut("10.3.0.1"));
        for (var i = 0; i < PairingSecrets.MaxFailedAttempts; i++)
        {
            full.RecordFailure($"10.3.0.{i + 1}");
        }

        Assert.True(full.IsLockedOut("10.2.0.0"));
        Assert.True(full.IsLockedOut("10.3.0.99"));
        Assert.Equal(PairingAttemptLimiter.MaxTrackedClients, full.TrackedClientCount);
    }

    [Fact]
    public void Router_RechecksPairing_WhenDispatchedWorkRuns()
    {
        var pairing = PhonePairingSession.Start("127.0.0.1", 8787, () => "LATE01");
        var goLives = 0;
        var surface = new LocalControlSurface(
            goLive: () => goLives++,
            stop: () => { },
            new AudioMixer(),
            new LayoutSession(new PreviewLayerGraph()),
            status: () => StreamStatus.Stopped,
            loadWarningPlain: () => null);
        var router = new LocalLanControlRouter(pairing, surface, "p", "r", dispatch: work =>
        {
            pairing.Revoke();
            return work();
        });

        var response = router.Handle(new LocalLanRequest(
            "POST", "/api/remote/command", "code=LATE01", Body: """{"action":"go-live"}""", Host: "127.0.0.1"));

        Assert.Equal(403, response.StatusCode);
        Assert.Equal(0, goLives);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Router_RejectsMissingHost(string? host)
    {
        var router = CreateRouter("NOHOST");
        Assert.Equal(403, router.Handle(new LocalLanRequest("GET", "/remote", "code=NOHOST", null, Host: host)).StatusCode);
        Assert.Equal(403, router.Handle(new LocalLanRequest("GET", "/health", null, null, Host: host)).StatusCode);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("99")]
    [InlineData("-1")]
    [InlineData("+1")]
    [InlineData("Screen,Camera")]
    public void Router_RejectsNonNamedLayouts(string layout)
    {
        var layouts = new LayoutSession(new PreviewLayerGraph());
        layouts.Apply(NamedLayoutKind.Camera);
        var surface = new LocalControlSurface(
            goLive: () => { },
            stop: () => { },
            new AudioMixer(),
            layouts,
            status: () => StreamStatus.Stopped,
            loadWarningPlain: () => null);
        var router = new LocalLanControlRouter("LAY001", surface, "p", "r");

        var response = router.Handle(new LocalLanRequest(
            "POST",
            "/api/remote/command",
            "code=LAY001",
            Body: $$"""{"action":"apply-layout","layout":"{{layout}}"}""",
            Host: "127.0.0.1"));

        Assert.Equal(400, response.StatusCode);
        Assert.Equal(NamedLayoutKind.Camera, layouts.Current);
    }

    [Fact]
    public void Router_AcceptsLayoutDisplayName()
    {
        var layouts = new LayoutSession(new PreviewLayerGraph());
        var surface = new LocalControlSurface(
            goLive: () => { },
            stop: () => { },
            new AudioMixer(),
            layouts,
            status: () => StreamStatus.Stopped,
            loadWarningPlain: () => null);
        var router = new LocalLanControlRouter("LAY002", surface, "p", "r");

        var response = router.Handle(new LocalLanRequest(
            "POST",
            "/api/remote/command",
            "code=LAY002",
            Body: """{"action":"apply-layout","layout":"Screen and camera"}""",
            Host: "127.0.0.1"));

        Assert.Equal(200, response.StatusCode);
        Assert.Equal(NamedLayoutKind.ScreenAndCamera, layouts.Current);
    }

    [Fact]
    public void Router_RejectsSpoofedHostAndOrigin()
    {
        var pairing = PhonePairingSession.Start("192.168.1.20", 8787, () => "HOST01");
        var router = new LocalLanControlRouter(
            pairing,
            CreateSurface(),
            "p",
            "r",
            allowedHosts: new[] { "192.168.1.20", "127.0.0.1" });

        Assert.Equal(403, router.Handle(new LocalLanRequest(
            "GET", "/remote", "code=HOST01", null, Host: "evil.example")).StatusCode);
        Assert.Equal(403, router.Handle(new LocalLanRequest(
            "GET",
            "/remote",
            "code=HOST01",
            null,
            Host: "192.168.1.20:8787",
            Origin: "http://evil.example")).StatusCode);
        Assert.Equal(200, router.Handle(new LocalLanRequest(
            "GET",
            "/remote",
            "code=HOST01",
            null,
            Host: "192.168.1.20:8787",
            Origin: "http://192.168.1.20:8787")).StatusCode);
    }

    [Fact]
    public void Router_SaveReplayTakeAndPrivacy_DriveSurface()
    {
        var saved = 0;
        var taken = 0;
        var privacy = false;
        var surface = new LocalControlSurface(
            goLive: () => { },
            stop: () => { },
            new AudioMixer(),
            new LayoutSession(new PreviewLayerGraph()),
            status: () => StreamStatus.Stopped,
            loadWarningPlain: () => null,
            saveReplay: () => saved++,
            take: () => taken++,
            setPrivacyOff: off => privacy = off,
            privacyOff: () => privacy,
            replayEnabled: () => true,
            studioEnabled: () => true);

        var router = new LocalLanControlRouter("CMD542", surface, "p", "r");
        Assert.Equal(200, router.Handle(new LocalLanRequest(
            "POST", "/api/remote/command", "code=CMD542", Body: """{"action":"save-replay"}""", Host: "127.0.0.1")).StatusCode);
        Assert.Equal(200, router.Handle(new LocalLanRequest(
            "POST", "/api/remote/command", "code=CMD542", Body: """{"action":"take"}""", Host: "127.0.0.1")).StatusCode);
        Assert.Equal(200, router.Handle(new LocalLanRequest(
            "POST", "/api/remote/command", "code=CMD542", Body: """{"action":"set-privacy-off","privacyOff":true}""", Host: "127.0.0.1")).StatusCode);
        Assert.Equal(1, saved);
        Assert.Equal(1, taken);
        Assert.True(privacy);
    }

    [Fact]
    public void DiagnosticRedactor_ScrubsPairingCodesFromUrls()
    {
        var redacted = DiagnosticRedactor.Redact(
            "open http://192.168.1.20:8787/remote?code=SECRET",
            "SECRET");
        Assert.DoesNotContain("SECRET", redacted, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HttpServer_ServesRemote_ThenStopsCleanly()
    {
        var pairing = PhonePairingSession.Start("127.0.0.1", 8787, () => "HTTP01");
        var router = new LocalLanControlRouter(pairing, CreateSurface(), "<html>phone</html>", "<html>PulseCast Remote</html>");
        using var server = new LocalLanHttpServer();
        server.Start(router, "127.0.0.1", 0);
        Assert.True(server.IsRunning);

        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        var health = await client.GetAsync($"http://127.0.0.1:{server.Port}/health");
        Assert.Equal(System.Net.HttpStatusCode.OK, health.StatusCode);

        var denied = await client.GetAsync($"http://127.0.0.1:{server.Port}/remote?code=WRONG1");
        Assert.Equal(System.Net.HttpStatusCode.Forbidden, denied.StatusCode);

        var ok = await client.GetAsync($"http://127.0.0.1:{server.Port}/remote?code=HTTP01");
        Assert.Equal(System.Net.HttpStatusCode.OK, ok.StatusCode);
        Assert.Contains("PulseCast Remote", await ok.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        var port = server.Port;
        server.Stop();
        Assert.False(server.IsRunning);

        using var probe = new TcpClient();
        await Assert.ThrowsAnyAsync<Exception>(() => probe.ConnectAsync("127.0.0.1", port));
    }

    [Fact]
    public async Task HttpServer_ClosesStalledClient_AfterReadTimeout()
    {
        using var server = new LocalLanHttpServer();
        var stage = "starting listener";
        try
        {
            server.Start(CreateRouter("SLOW01"), "127.0.0.1", 0, readTimeout: TimeSpan.FromMilliseconds(300));

            stage = "connecting stalled client";
            using var stalled = new TcpClient();
            await stalled.ConnectAsync("127.0.0.1", server.Port);
            var stream = stalled.GetStream();
            await stream.WriteAsync(Encoding.ASCII.GetBytes("GET /health HTTP/1.1\r\n"));

            stage = "waiting for server to close stalled client";
            await AssertClosedByServer(stream, TimeSpan.FromSeconds(5));
            stage = "waiting for connection slot release";
            await WaitUntil(() => server.ActiveConnections == 0);

            stage = "follow-up health request";
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
            var health = await client.GetAsync($"http://127.0.0.1:{server.Port}/health");
            Assert.Equal(System.Net.HttpStatusCode.OK, health.StatusCode);
        }
        catch (Exception ex)
        {
            // Temporary CI diagnostics: public check annotations otherwise hide the test name.
            var detail = $"Stage={stage}; IsRunning={server.IsRunning}; ActiveConnections={server.ActiveConnections}; "
                         + $"{ex.GetType().Name}: {ex.Message}";
            Console.WriteLine("::error title=Stalled client CI diagnostic::" + EscapeWorkflowCommandData(detail));
            throw;
        }
    }

    [Fact]
    public async Task HttpServer_ClosesStalledClient_StressDiagnostics()
    {
        // Temporary CI reproduction: exercise the unchanged deadline repeatedly.
        for (var iteration = 0; iteration < 20; iteration++)
        {
            await HttpServer_ClosesStalledClient_AfterReadTimeout();
        }
    }

    [Fact]
    public async Task HttpServer_RejectsConnectionsAboveCap_AndReleasesPermits()
    {
        using var server = new LocalLanHttpServer();
        server.Start(CreateRouter("CAP001"), "127.0.0.1", 0, maxConnections: 2, readTimeout: TimeSpan.FromSeconds(20));

        using var first = new TcpClient();
        using var second = new TcpClient();
        await first.ConnectAsync("127.0.0.1", server.Port);
        await second.ConnectAsync("127.0.0.1", server.Port);
        await WaitUntil(() => server.ActiveConnections == 2);

        using var excess = new TcpClient();
        await excess.ConnectAsync("127.0.0.1", server.Port);
        await AssertClosedByServer(excess.GetStream(), TimeSpan.FromSeconds(5));
        Assert.Equal(2, server.ActiveConnections);

        first.Close();
        second.Close();
        await WaitUntil(() => server.ActiveConnections == 0);

        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        for (var i = 0; i < 5; i++)
        {
            var health = await client.GetAsync($"http://127.0.0.1:{server.Port}/health");
            Assert.Equal(System.Net.HttpStatusCode.OK, health.StatusCode);
            await WaitUntil(() => server.ActiveConnections == 0);
        }
    }

    [Fact]
    public async Task HttpServer_PassesClientIpToLimiter()
    {
        var limiter = new PairingAttemptLimiter();
        var pairing = PhonePairingSession.Start("127.0.0.1", 8787, () => "IPTEST");
        var router = new LocalLanControlRouter(pairing, CreateSurface(), "p", "r", limiter);
        using var server = new LocalLanHttpServer();
        server.Start(router, "127.0.0.1", 0);

        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        for (var i = 0; i < PairingSecrets.MaxFailedAttempts; i++)
        {
            var denied = await client.GetAsync($"http://127.0.0.1:{server.Port}/remote?code=WRONG1");
            Assert.Equal(System.Net.HttpStatusCode.Forbidden, denied.StatusCode);
        }

        Assert.True(limiter.IsLockedOut("127.0.0.1"));
        Assert.False(limiter.IsLockedOut("unknown"));
    }

    private static async Task AssertClosedByServer(NetworkStream stream, TimeSpan within)
    {
        using var timeout = new CancellationTokenSource(within);
        var buffer = new byte[64];
        try
        {
            var read = await stream.ReadAsync(buffer, timeout.Token);
            Assert.Equal(0, read);
        }
        catch (IOException)
        {
            // A reset also means the server closed the connection.
        }
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "Timed out waiting for the listener state.");
            await Task.Delay(20);
        }
    }

    private static string EscapeWorkflowCommandData(string value) =>
        value.Replace("%", "%25", StringComparison.Ordinal)
            .Replace("\r", "%0D", StringComparison.Ordinal)
            .Replace("\n", "%0A", StringComparison.Ordinal);

    private static LocalLanRequest StatusRequest(string code, string clientIp) =>
        new("GET", "/api/remote/status", "code=" + code, null, Host: "127.0.0.1", ClientIp: clientIp);

    private static LocalLanControlRouter CreateRouter(string code) =>
        new(code, CreateSurface(), "p", "r");

    private static LocalControlSurface CreateSurface() =>
        new(
            goLive: () => { },
            stop: () => { },
            new AudioMixer(),
            new LayoutSession(new PreviewLayerGraph()),
            status: () => StreamStatus.Stopped,
            loadWarningPlain: () => null);
}
