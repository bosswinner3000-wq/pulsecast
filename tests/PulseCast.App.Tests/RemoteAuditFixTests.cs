using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using PulseCast.App.Capture;
using PulseCast.App.Capture.Phone;
using PulseCast.App.Services;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Regression tests for remote lockouts, phone mute, addressing, lifetime, late results, and limits.</summary>
public class RemoteAuditFixTests
{
    private const string Code = "AUDIT5";
    private const string Phone = "192.168.1.20";

    [Fact]
    public void MissingCodes_AreRejected_WithoutLockingOutTheClient()
    {
        var router = Router(Surface());
        for (var i = 0; i < PairingSecrets.MaxFailedAttempts + 2; i++)
        {
            Assert.Equal(403, router.Handle(new LocalLanRequest("GET", "/favicon.ico", null, null, "127.0.0.1", ClientIp: Phone)).StatusCode);
            Assert.Equal(403, router.Handle(Status("")).StatusCode);
        }

        Assert.Equal(200, router.Handle(Status(Code)).StatusCode);
    }

    [Fact]
    public void CodeFromTheLastSession_DoesNotLockOut_ButWrongCodesStillDo()
    {
        var host = Host();
        try
        {
            host.Toggle();
            var old = host.Pairing!.PairingCode;
            host.Toggle();
            host.Toggle();
            var router = host.Router!;
            for (var i = 0; i < PairingSecrets.MaxFailedAttempts + 2; i++)
            {
                Assert.Equal(403, router.Handle(Status(old)).StatusCode);
            }

            Assert.Equal(200, router.Handle(Status(host.Pairing!.PairingCode)).StatusCode);
            for (var i = 0; i < PairingSecrets.MaxFailedAttempts; i++)
            {
                Assert.Equal(403, router.Handle(Status("WRONG!")).StatusCode);
            }

            Assert.Equal(429, router.Handle(Status(host.Pairing!.PairingCode)).StatusCode);
        }
        finally { host.Stop(); }
    }

    [Fact]
    public void Page_StopsPollingAfter403()
    {
        var html = RemoteControlPage.RenderHtml(new RemoteControlPageModel(Code, ["Screen"]));
        Assert.Contains("clearInterval(pollTimer)", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Remote_MutesThePhoneMicrophone_AndReportsIt()
    {
        var mixer = new AudioMixer();
        var router = Router(Surface(mixer));
        var response = router.Handle(Command("""{"action":"set-phone-mic-muted","muted":true}"""));
        Assert.Equal(200, response.StatusCode);
        Assert.True(mixer.Phone.IsMuted);
        Assert.False(mixer.Microphone.IsMuted);
        Assert.True(Json(router.Handle(Status(Code))).GetProperty("phoneMicMuted").GetBoolean());
        Assert.Contains("set-phone-mic-muted", RemoteControlPage.RenderHtml(new RemoteControlPageModel(Code, ["Screen"])));
    }

    [Fact]
    public void MuteHotkey_CoversThePhoneMicrophone_WhenInUse()
    {
        var mixer = new AudioMixer();
        var surface = Surface(mixer);
        surface.ToggleMute();
        Assert.True(mixer.Microphone.IsMuted);
        Assert.True(mixer.Phone.IsMuted);

        surface.ToggleMute();
        Assert.False(mixer.Microphone.IsMuted);
        Assert.False(mixer.Phone.IsMuted);

        // One microphone is still live, so the hotkey mutes it and later restores only that one.
        mixer.Microphone.IsMuted = true;
        surface.ToggleMute();
        Assert.True(mixer.Microphone.IsMuted);
        Assert.True(mixer.Phone.IsMuted);

        surface.ToggleMute();
        Assert.True(mixer.Microphone.IsMuted);
        Assert.False(mixer.Phone.IsMuted);
    }

    [Fact]
    public void MuteHotkey_ForgetsWhatItMuted_AfterAManualChange()
    {
        var mixer = new AudioMixer();
        var surface = Surface(mixer);
        mixer.Microphone.IsMuted = true;
        surface.ToggleMute();

        // Unmuted and muted again by hand, so both are now muted manually.
        mixer.Phone.IsMuted = false;
        mixer.Phone.IsMuted = true;
        surface.ToggleMute();
        Assert.False(mixer.Microphone.IsMuted);
        Assert.False(mixer.Phone.IsMuted);
    }

    [Fact]
    public void Host_AdvertisesAndBindsTheChosenLocalAddress()
    {
        var host = new RemoteHost(Surface(), () => new Inline(), port: FreePort()) { FindAddress = () => IPAddress.Parse("127.0.0.2") };
        try
        {
            host.Toggle();
            Assert.Equal("127.0.0.2", new Uri(host.Pairing!.RemoteUrl).Host);
            Assert.Equal("127.0.0.2", host.Server!.BindAddress);
        }
        finally { host.Stop(); }
    }

    [Fact]
    public void Host_WithoutALocalNetwork_ExplainsInsteadOfStarting()
    {
        var host = new RemoteHost(Surface(), () => new Inline(), port: FreePort()) { FindAddress = () => null };
        try
        {
            host.Toggle();
            Assert.False(host.Server is { IsRunning: true });
            Assert.True(host.NoLocalNetwork);
        }
        finally { host.Stop(); }
    }

    [Theory]
    [InlineData("0.0.0.0")]
    [InlineData("8.8.8.8")]
    public void Server_RefusesNonLocalBind(string address)
    {
        using var server = new LocalLanHttpServer();
        Assert.Throws<ArgumentException>(() => server.Start(Router(Surface()), address, 0));
    }

    [Fact]
    public async Task Server_CapsConnectionsPerClient()
    {
        using var server = new LocalLanHttpServer();
        server.Start(Router(Surface()), "127.0.0.1", 0, readTimeout: TimeSpan.FromSeconds(20));
        var held = new List<TcpClient>();
        try
        {
            for (var i = 0; i < PhoneCameraServer.MaxConnectionsPerClient; i++)
            {
                var c = new TcpClient();
                held.Add(c);
                await c.ConnectAsync("127.0.0.1", server.Port);
            }

            using var excess = new TcpClient();
            await excess.ConnectAsync("127.0.0.1", server.Port);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try { Assert.Equal(0, await excess.GetStream().ReadAsync(new byte[8], timeout.Token)); }
            catch (Exception ex) when (ex is IOException or SocketException) { }

            // Another device still gets through.
            using var other = new TcpClient(new IPEndPoint(IPAddress.Parse("127.0.0.2"), 0));
            await other.ConnectAsync("127.0.0.1", server.Port);
            await other.GetStream().WriteAsync(Encoding.ASCII.GetBytes("GET /health HTTP/1.1\r\nHost: 127.0.0.1\r\n\r\n"));
            var reply = await new StreamReader(other.GetStream()).ReadToEndAsync(timeout.Token);
            Assert.StartsWith("HTTP/1.1 200", reply);
        }
        finally { held.ForEach(c => c.Dispose()); }
    }

    [Fact]
    public void ActiveUse_ExtendsRemote_UpToTheMaximum()
    {
        var now = new DateTimeOffset(2027, 1, 2, 12, 0, 0, TimeSpan.Zero);
        var start = now;
        var host = Host(() => now);
        try
        {
            host.Toggle();
            var router = host.Router!;
            var code = host.Pairing!.PairingCode;
            while (now - start + TimeSpan.FromMinutes(20) < TimeSpan.FromHours(12))
            {
                now += TimeSpan.FromMinutes(20);
                Assert.Equal(200, router.Handle(Status(code)).StatusCode);
            }

            Assert.Equal(start + TimeSpan.FromHours(12), host.Pairing!.ExpiresAtUtc);
            now = start + TimeSpan.FromHours(12);
            Assert.Equal(403, router.Handle(Status(code)).StatusCode);
        }
        finally { host.Stop(); }
    }

    [Fact]
    public void IdleRemote_StillExpires_AndWrongCodesDoNotExtendIt()
    {
        var now = new DateTimeOffset(2027, 1, 2, 12, 0, 0, TimeSpan.Zero);
        var host = Host(() => now);
        try
        {
            host.Toggle();
            var expires = host.Pairing!.ExpiresAtUtc;
            now += TimeSpan.FromMinutes(20);
            Assert.Equal(403, host.Router!.Handle(Status("WRONG!")).StatusCode);
            Assert.Equal(expires, host.Pairing!.ExpiresAtUtc);
            now += TimeSpan.FromMinutes(11);
            Assert.Equal(403, host.Router!.Handle(Status(host.Pairing!.PairingCode)).StatusCode);
        }
        finally { host.Stop(); }
    }

    [Fact]
    public async Task SlowCommand_ReportsItsOutcomeInLaterStatus()
    {
        var gate = new TaskCompletionSource<string?>();
        var router = Router(Surface(begin: _ => gate.Task), TimeSpan.FromMilliseconds(20));
        var accepted = router.Handle(Command("""{"action":"save-replay"}"""));
        Assert.Equal(202, accepted.StatusCode);
        var id = Json(accepted).GetProperty("commandId").GetInt64();
        Assert.False(Json(router.Handle(Status(Code))).TryGetProperty("lateResults", out _));

        gate.SetResult("The replay could not be saved.");
        JsonElement status = default;
        var deadline = DateTime.UtcNow.AddSeconds(5);
        do
        {
            await Task.Delay(10);
            status = Json(router.Handle(Status(Code)));
        } while (!status.TryGetProperty("lateResults", out _) && DateTime.UtcNow < deadline);

        var result = status.GetProperty("lateResults")[0];
        Assert.Equal(id, result.GetProperty("id").GetInt64());
        Assert.Equal("The replay could not be saved.", result.GetProperty("error").GetString());
        Assert.Contains("status.lateResults", RemoteControlPage.RenderHtml(new RemoteControlPageModel(Code, ["Screen"])));
    }

    [Fact]
    public void Page_TracksEachSlowCommandSeparately()
    {
        var html = RemoteControlPage.RenderHtml(new RemoteControlPageModel(Code, ["Screen"]));
        Assert.Contains("waitingFor[status.commandId]", html, StringComparison.Ordinal);
        Assert.Contains("delete waitingFor[result.id]", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Page_IgnoresCommandRepliesAfterTheSessionEnds()
    {
        var html = RemoteControlPage.RenderHtml(new RemoteControlPageModel(Code, ["Screen"]));
        Assert.Equal(2, html.Split("if (ended || generation !== commandGeneration) return;").Length - 1);
        Assert.Matches(@"catch \(e\) \{\s+if \(ended\) return;", html);
    }

    private static LocalLanRequest Status(string code) =>
        new("GET", "/api/remote/status", "code=" + code, null, "127.0.0.1", ClientIp: Phone);

    private static LocalLanRequest Command(string body) =>
        new("POST", "/api/remote/command", "code=" + Code, body, "127.0.0.1", ClientIp: Phone);

    private static JsonElement Json(LocalLanResponse r)
    {
        using var doc = JsonDocument.Parse(r.BodyText);
        return doc.RootElement.Clone();
    }

    private static LocalControlSurface Surface(AudioMixer? mixer = null, Func<string, Task<string?>?>? begin = null) =>
        new(() => { }, () => { }, mixer ?? new AudioMixer(), new LayoutSession(new PreviewLayerGraph()),
            () => StreamStatus.Stopped, () => null)
        { BeginCommand = begin, PhoneMicrophoneInUse = () => true };

    private static LocalLanControlRouter Router(ILocalControlSurface surface, TimeSpan? wait = null) =>
        new(Code, surface, "p", "r") { CommandWait = wait ?? TimeSpan.FromSeconds(3) };

    private static RemoteHost Host(Func<DateTimeOffset>? clock = null) =>
        new(Surface(), () => new Inline(), "127.0.0.1", FreePort()) { UtcNow = clock };

    private static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private sealed class Inline : IUiThreadDispatcher
    {
        public T Invoke<T>(Func<T> func) => func();
        public void Detach() { }
    }
}
