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

        Assert.Equal(403, router.Handle(new LocalLanRequest("GET", "/api/remote/status", null, null)).StatusCode);
        Assert.Equal(400, router.Handle(new LocalLanRequest("GET", "/../secret", "code=SAFE01", null)).StatusCode);
        Assert.Equal(413, router.Handle(new LocalLanRequest(
            "POST",
            "/api/remote/command",
            "code=SAFE01",
            Body: new string('x', LocalLanControlRouter.MaxBodyBytes + 1))).StatusCode);
        Assert.Equal(400, router.Handle(new LocalLanRequest(
            "POST",
            "/api/remote/command",
            "code=SAFE01",
            Body: "{not-json")).StatusCode);
        Assert.Equal(200, router.Handle(new LocalLanRequest("GET", "/health", null, null)).StatusCode);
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
            Assert.Equal(403, router.Handle(new LocalLanRequest("GET", "/remote", "code=WRONG1", null)).StatusCode);
        }

        Assert.Equal(429, router.Handle(new LocalLanRequest("GET", "/remote", "code=LIMIT1", null)).StatusCode);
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
            "POST", "/api/remote/command", "code=CMD542", Body: """{"action":"save-replay"}""")).StatusCode);
        Assert.Equal(200, router.Handle(new LocalLanRequest(
            "POST", "/api/remote/command", "code=CMD542", Body: """{"action":"take"}""")).StatusCode);
        Assert.Equal(200, router.Handle(new LocalLanRequest(
            "POST", "/api/remote/command", "code=CMD542", Body: """{"action":"set-privacy-off","privacyOff":true}""")).StatusCode);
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
