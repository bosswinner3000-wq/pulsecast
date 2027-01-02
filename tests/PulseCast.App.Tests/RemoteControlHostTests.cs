using System.Text.Json;
using PulseCast.App.Capture;
using PulseCast.App.Capture.Phone;
using PulseCast.App.Services;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Milestone 5.4: LAN router for remote page + status/command API (same Wi-Fi pairing).</summary>
public class RemoteControlHostTests
{
    [Fact]
    public void PairingSession_ExposesRemoteUrl_AlongsidePhoneUrl_SameCode()
    {
        var session = PhonePairingSession.Start("192.168.1.20", 8787, () => "REMOTE1");
        Assert.Contains("/phone?code=REMOTE1", session.PairingUrl, StringComparison.Ordinal);
        Assert.Contains("/remote?code=REMOTE1", session.RemoteUrl, StringComparison.Ordinal);
        Assert.Equal("REMOTE1", session.PairingCode);
        Assert.Contains("192.168.1.20", session.RemoteUrl, StringComparison.Ordinal);
        Assert.Equal(session.RemoteUrl, session.RemoteQrPayload);
    }

    [Fact]
    public void PairingHonesty_AllowsCameraAndRemoteTogether_NativeAppSeparate()
    {
        var session = PhonePairingSession.Start("10.0.0.2", 8787, () => "ABCD12");
        Assert.Contains("together", session.IngestHonestyNote, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("native", session.IngestHonestyNote, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("local network", session.IngestHonestyNote, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("not this path", session.IngestHonestyNote, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void RemoteControlPage_HasLayoutMuteGoLiveAndStatus_NoStoreInstallClaim()
    {
        var html = RemoteControlPage.RenderHtml(new RemoteControlPageModel(
            PairingCode: "AB12CD",
            LayoutLabels: new[] { "Screen", "Screen and camera", "Camera" }));

        Assert.Contains("PulseCast Remote", html, StringComparison.Ordinal);
        Assert.Contains("AB12CD", html, StringComparison.Ordinal);
        Assert.Contains("Go live", html, StringComparison.Ordinal);
        Assert.Contains("Stop", html, StringComparison.Ordinal);
        Assert.Contains("Mute mic", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Mute computer sound", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("id=\"muteMic\" aria-pressed=\"false\">Mute mic</button>", html, StringComparison.Ordinal);
        Assert.Contains("id=\"muteDesktop\" aria-pressed=\"false\">Mute computer sound</button>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Unmute mic", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Unmute desktop", html, StringComparison.Ordinal);
        Assert.Contains("commandError", html, StringComparison.Ordinal);
        Assert.Contains("pollError", html, StringComparison.Ordinal);
        Assert.Contains("AbortController", html, StringComparison.Ordinal);
        Assert.Contains("commandGeneration", html, StringComparison.Ordinal);
        Assert.Contains("controller.abort()", html, StringComparison.Ordinal);
        Assert.Contains("PulseCast is busy. Try again.", html, StringComparison.Ordinal);
        Assert.Contains("Request timed out", html, StringComparison.Ordinal);
        Assert.Contains("without replaying", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(">Hide everything</button>", html, StringComparison.Ordinal);
        Assert.Contains("Save replay", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(">Show this now</button>", html, StringComparison.Ordinal);
        Assert.Contains("prefers-reduced-motion", html, StringComparison.Ordinal);
        Assert.Contains("focus-visible", html, StringComparison.Ordinal);
        Assert.Contains("max-width: 360px", html, StringComparison.Ordinal);
        Assert.Contains("Loading status", html, StringComparison.Ordinal);
        Assert.Contains("Skip to status", html, StringComparison.Ordinal);
        Assert.Contains("aria-pressed", html, StringComparison.Ordinal);
        Assert.Contains("role=\"alert\"", html, StringComparison.Ordinal);
        Assert.Contains("Screen", html, StringComparison.Ordinal);
        Assert.Contains("streaming", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("sync", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("App Store", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Play Store", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("same Wi-Fi", html, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Router_ServesRemotePage_AndRejectsWrongCode()
    {
        var surface = CreateSurface();
        var router = new LocalLanControlRouter(
            pairingCode: "AB12CD",
            surface,
            phonePageHtml: "<html>phone</html>",
            remotePageHtml: RemoteControlPage.RenderHtml(new RemoteControlPageModel("AB12CD", new[] { "Screen" })));

        var bad = router.Handle(new LocalLanRequest("GET", "/remote", "code=WRONG", Body: null, Host: "127.0.0.1"));
        Assert.Equal(403, bad.StatusCode);

        var ok = router.Handle(new LocalLanRequest("GET", "/remote", "code=AB12CD", Body: null, Host: "127.0.0.1"));
        Assert.Equal(200, ok.StatusCode);
        Assert.Contains("PulseCast Remote", ok.BodyText, StringComparison.Ordinal);
        Assert.Contains("text/html", ok.ContentType, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Router_PhoneAndRemote_ShareSamePairingCode()
    {
        var surface = CreateSurface();
        var router = new LocalLanControlRouter(
            pairingCode: "SHARE1",
            surface,
            phonePageHtml: "<html>camera</html>",
            remotePageHtml: "<html>remote</html>");

        var phone = router.Handle(new LocalLanRequest("GET", "/phone", "code=SHARE1", Body: null, Host: "127.0.0.1"));
        var remote = router.Handle(new LocalLanRequest("GET", "/remote", "code=SHARE1", Body: null, Host: "127.0.0.1"));
        Assert.Equal(200, phone.StatusCode);
        Assert.Equal(200, remote.StatusCode);
        Assert.Contains("camera", phone.BodyText, StringComparison.Ordinal);
        Assert.Contains("remote", remote.BodyText, StringComparison.Ordinal);
    }

    [Fact]
    public void Router_StatusAndCommands_DriveLocalControlSurface()
    {
        var mixer = new AudioMixer();
        var layouts = new LayoutSession(new PreviewLayerGraph());
        layouts.Apply(NamedLayoutKind.Screen);
        var streaming = false;
        var surface = new LocalControlSurface(
            goLive: () => streaming = true,
            stop: () => streaming = false,
            mixer,
            layouts,
            status: () => streaming ? StreamStatus.Running : StreamStatus.Stopped,
            loadWarningPlain: () => streaming ? "Dropped frames — try Lower video quality." : null);

        var router = new LocalLanControlRouter(
            pairingCode: "CMD001",
            surface,
            phonePageHtml: "p",
            remotePageHtml: "r");

        var status0 = router.Handle(new LocalLanRequest("GET", "/api/remote/status", "code=CMD001", Body: null, Host: "127.0.0.1"));
        Assert.Equal(200, status0.StatusCode);
        using (var doc = JsonDocument.Parse(status0.BodyText))
        {
            Assert.False(doc.RootElement.GetProperty("streaming").GetBoolean());
            Assert.Equal("Not streaming", doc.RootElement.GetProperty("streamStatus").GetString());
        }

        var goLive = router.Handle(new LocalLanRequest(
            "POST",
            "/api/remote/command",
            "code=CMD001",
            Body: """{"action":"go-live"}""", Host: "127.0.0.1"));
        Assert.Equal(200, goLive.StatusCode);
        Assert.True(streaming);

        router.Handle(new LocalLanRequest(
            "POST",
            "/api/remote/command",
            "code=CMD001",
            Body: """{"action":"set-mic-muted","muted":true}""", Host: "127.0.0.1"));
        Assert.True(mixer.Microphone.IsMuted);

        router.Handle(new LocalLanRequest(
            "POST",
            "/api/remote/command",
            "code=CMD001",
            Body: """{"action":"set-desktop-muted","muted":true}""", Host: "127.0.0.1"));
        Assert.True(mixer.Desktop.IsMuted);

        router.Handle(new LocalLanRequest(
            "POST",
            "/api/remote/command",
            "code=CMD001",
            Body: """{"action":"apply-layout","layout":"Camera"}""", Host: "127.0.0.1"));
        Assert.Equal(NamedLayoutKind.Camera, layouts.Current);

        var status1 = router.Handle(new LocalLanRequest("GET", "/api/remote/status", "code=CMD001", Body: null, Host: "127.0.0.1"));
        using (var doc = JsonDocument.Parse(status1.BodyText))
        {
            Assert.True(doc.RootElement.GetProperty("streaming").GetBoolean());
            Assert.Equal("Streaming", doc.RootElement.GetProperty("streamStatus").GetString());
            Assert.Contains("Dropped frames", doc.RootElement.GetProperty("loadWarning").GetString(), StringComparison.Ordinal);
            Assert.Equal("Camera", doc.RootElement.GetProperty("layout").GetString());
            Assert.True(doc.RootElement.GetProperty("micMuted").GetBoolean());
            Assert.True(doc.RootElement.GetProperty("desktopMuted").GetBoolean());
        }

        router.Handle(new LocalLanRequest(
            "POST",
            "/api/remote/command",
            "code=CMD001",
            Body: """{"action":"stop"}""", Host: "127.0.0.1"));
        Assert.False(streaming);
    }

    [Fact]
    public void PlatformHonesty_Constants_StateNativeSeparate_BrowserCameraStays_LocalOnly()
    {
        Assert.Contains("separate product", PulseCastRemote.NativeAppHonesty, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("QR", PulseCastRemote.CombinedHonesty, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("pairing code", PulseCastRemote.NativeAppHonesty, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("no-install", PulseCastRemote.BrowserCameraHonesty, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("local network", PulseCastRemote.LocalNetworkHonesty, StringComparison.OrdinalIgnoreCase);
    }

    private static LocalControlSurface CreateSurface() =>
        new(
            goLive: () => { },
            stop: () => { },
            new AudioMixer(),
            new LayoutSession(new PreviewLayerGraph()),
            status: () => StreamStatus.Stopped,
            loadWarningPlain: () => null);
}
