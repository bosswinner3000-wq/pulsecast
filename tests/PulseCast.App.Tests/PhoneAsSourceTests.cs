using PulseCast.App.Capture;
using PulseCast.App.Capture.Camera;
using PulseCast.App.Capture.Phone;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Milestone 3.3: Use my phone — USB webcam, Windows connected camera, browser QR path.</summary>
public class PhoneAsSourceTests
{
    [Theory]
    [InlineData("Pixel 8 Android Webcam", CameraDeviceKind.Phone)]
    [InlineData("Android Webcam", CameraDeviceKind.Phone)]
    [InlineData("Galaxy S24 Phone Link Camera", CameraDeviceKind.Phone)]
    [InlineData("Connected camera", CameraDeviceKind.Phone)]
    [InlineData("Phone Link Camera", CameraDeviceKind.Phone)]
    [InlineData("Link to Windows Camera", CameraDeviceKind.Phone)]
    [InlineData("Logitech C920", CameraDeviceKind.Webcam)]
    [InlineData("Elgato Cam Link 4K", CameraDeviceKind.CaptureCard)]
    public void Classifier_MapsPhoneUsbAndWindowsConnected_WithoutRemoteControlClaims(
        string plainName,
        CameraDeviceKind expected)
    {
        Assert.Equal(expected, CameraDeviceClassifier.Classify(plainName));
    }

    [Fact]
    public void SourceCatalog_YourPhone_IsLive_WithHonestPlatformLimits()
    {
        var entry = SourceCatalog.Get(SourceKind.YourPhone);
        Assert.False(entry.IsStub);
        Assert.Contains("Use my phone", entry.HonestyNote, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("USB", entry.HonestyNote, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Phone Link", entry.HonestyNote, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("not wired", entry.HonestyNote, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("scan QR", entry.HonestyNote, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("8787", entry.HonestyNote, StringComparison.Ordinal);
        Assert.DoesNotContain("deferred", entry.HonestyNote, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("5.4", entry.HonestyNote, StringComparison.Ordinal);
        Assert.Contains("together", entry.HonestyNote, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("separate product", entry.HonestyNote, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("not guaranteed", entry.HonestyNote, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("not this path", entry.HonestyNote, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SimulatedEnumerator_IncludesUsbPhoneWebcam_ByPlainName()
    {
        var devices = SimulatedCameraDeviceEnumerator.CreateDemo().Enumerate();
        var phone = Assert.Single(devices, d => d.Kind == CameraDeviceKind.Phone);
        Assert.Equal("Pixel 8 Android Webcam", phone.PlainName);
        Assert.True(phone.IsUvcClassCompliant);
        Assert.Contains(phone.Modes, m => m.DisplayLabel == "1080p · 30 fps");
        Assert.Contains(phone.Modes, m => m.DisplayLabel == "720p · 30 fps");
        Assert.DoesNotContain(phone.Modes, m => m.DisplayLabel.Contains("120", StringComparison.Ordinal));
    }

    [Fact]
    public void Binder_PhoneLayer_BindsUsbPhoneDevice_FromHub()
    {
        var graph = new PreviewLayerGraph();
        using var hub = new CameraDeviceHub(
            SimulatedCameraDeviceEnumerator.CreateDemo(),
            new SimulatedCameraHotPlugWatcher());

        var layer = graph.AddFromSource(SourceKind.YourPhone);
        Assert.Equal(PreviewLayerKind.PhoneStub, layer.Kind);
        Assert.Equal(CameraDeviceKind.Phone, CameraLayerBinder.KindForLayer(layer.Kind));
        Assert.True(CameraLayerBinder.TryBindFromHub(layer, hub, CameraDeviceKind.Phone));

        Assert.Equal("Pixel 8 Android Webcam", layer.DisplayName);
        Assert.Equal("1080p · 30 fps", layer.BoundModeLabel);
        Assert.True(layer.IsBoundToDevice);
        Assert.False(layer.HasLiveCapture);
        Assert.True(layer.IsDeviceStub);
        Assert.Contains("Pixel 8", layer.HonestyNote, StringComparison.Ordinal);
        Assert.Contains(PreviewLayer.PreviewCaptureInactiveHonesty, layer.HonestyNote, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("placeholder", layer.HonestyNote, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("deferred", layer.HonestyNote, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void UseMyPhoneFlow_SelectsPluggedPhone_WhenAlreadyListed()
    {
        using var hub = new CameraDeviceHub(
            SimulatedCameraDeviceEnumerator.CreateDemo(),
            new SimulatedCameraHotPlugWatcher());

        var result = PhoneUseMyPhoneFlow.Resolve(hub, pairing: null);
        Assert.Equal(PhoneUseMyPhoneOutcome.SelectedExistingDevice, result.Outcome);
        Assert.NotNull(result.Device);
        Assert.Equal(CameraDeviceKind.Phone, result.Device!.Kind);
        Assert.Null(result.Pairing);
    }

    [Fact]
    public void UseMyPhoneFlow_ShowsQrPairing_WhenNoPhoneDevice()
    {
        using var hub = new CameraDeviceHub(
            new SimulatedCameraDeviceEnumerator(),
            new SimulatedCameraHotPlugWatcher());

        var pairing = PhonePairingSession.Start(
            lanHost: "192.168.1.40",
            port: 8787,
            codeFactory: () => "AB12CD");
        var result = PhoneUseMyPhoneFlow.Resolve(hub, pairing);

        Assert.Equal(PhoneUseMyPhoneOutcome.ShowBrowserPairing, result.Outcome);
        Assert.Null(result.Device);
        Assert.NotNull(result.Pairing);
        Assert.Equal(PhonePairingState.ShowingQr, result.Pairing!.State);
        Assert.Equal("AB12CD", result.Pairing.PairingCode);
        Assert.Contains("code=AB12CD", result.Pairing.PairingUrl, StringComparison.Ordinal);
        Assert.Contains("192.168.1.40", result.Pairing.PairingUrl, StringComparison.Ordinal);
        Assert.Equal(result.Pairing.PairingUrl, result.Pairing.QrPayload);
    }

    [Fact]
    public void PairingSession_BrowserConnect_BecomesYourPhoneSource_WithReconnectCopy()
    {
        var session = PhonePairingSession.Start("10.0.0.5", 8787, () => "ZZ99AA");
        Assert.Equal(PhonePairingState.ShowingQr, session.State);
        Assert.False(session.WebRtcIngestLive);

        session.MarkBrowserConnected("iPhone Safari");
        Assert.Equal(PhonePairingState.Connected, session.State);
        Assert.Equal("iPhone Safari", session.ConnectedPhoneLabel);
        Assert.Equal("Your phone", session.SourceDisplayName);
        Assert.Contains("Phone ·", session.QualityLabel, StringComparison.Ordinal);
        Assert.Contains("placeholder", session.StatusLine, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ready", session.StatusLine, StringComparison.OrdinalIgnoreCase);
        Assert.False(session.WebRtcIngestLive);
        Assert.Contains("not wired", session.IngestHonestyNote, StringComparison.OrdinalIgnoreCase);

        session.MarkWifiDropped();
        Assert.Equal(PhonePairingState.Reconnecting, session.State);
        Assert.Equal("Reconnecting", session.StatusLine);

        session.MarkBrowserConnected("iPhone Safari");
        Assert.Equal(PhonePairingState.Connected, session.State);
    }

    [Fact]
    public void PhoneWebAppPage_IsNoInstall_WithPlainControls_NoPlatformFeatures()
    {
        var html = PhoneWebAppPage.RenderHtml(new PhoneWebAppPageModel(
            PairingCode: "AB12CD",
            QualityOptions: new[] { "720p", "1080p", "Best the phone reports" }));

        Assert.Contains("PulseCast", html, StringComparison.Ordinal);
        Assert.Contains("AB12CD", html, StringComparison.Ordinal);
        Assert.Contains("flip camera", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("mute mic", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Unmute mic", html, StringComparison.Ordinal);
        Assert.Contains("aria-pressed", html, StringComparison.Ordinal);
        Assert.Contains("720p", html, StringComparison.Ordinal);
        Assert.Contains("1080p", html, StringComparison.Ordinal);
        Assert.Contains("Reconnecting", html, StringComparison.Ordinal);
        Assert.Contains("placeholder", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("live on the PC", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("tipping", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("live chat", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("App Store", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("remote control", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("prefers-reduced-motion", html, StringComparison.Ordinal);
        Assert.Contains("focus-visible", html, StringComparison.Ordinal);
        Assert.Contains("max-width: 360px", html, StringComparison.Ordinal);
        Assert.Contains("Loading camera", html, StringComparison.Ordinal);
    }

    [Fact]
    public void PairingSession_OpensWindowsMobileDevicesUri_ForFirstTimeLink()
    {
        Assert.Equal("ms-settings:mobile-devices", PhonePairingSession.WindowsMobileDevicesSettingsUri);
    }

    [Fact]
    public void PreviewLayer_PhoneWaiting_UsesLiveHonesty_NotDeferredStub()
    {
        var layer = PreviewLayer.CreateDefault(PreviewLayerKind.PhoneStub);
        Assert.True(layer.IsDeviceStub);
        Assert.Contains("Use my phone", layer.HonestyNote, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("not wired", layer.HonestyNote, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("scan QR", layer.HonestyNote, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("8787", layer.HonestyNote, StringComparison.Ordinal);
        Assert.DoesNotContain("deferred", layer.HonestyNote, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BoundPhoneWithoutFrames_StaysPlaceholder_UntilCaptureCopiesAFrame()
    {
        var layer = PreviewLayer.CreateDefault(PreviewLayerKind.PhoneStub);
        var phone = SimulatedCameraDeviceEnumerator.CreateDemo()
            .Enumerate()
            .Single(d => d.Kind == CameraDeviceKind.Phone);

        CameraLayerBinder.BindListedDevice(layer, phone);

        Assert.True(layer.IsBoundToDevice);
        Assert.False(layer.HasLiveCapture);
        Assert.True(layer.IsDeviceStub);
        Assert.Contains(PreviewLayer.PreviewCaptureInactiveHonesty, layer.HonestyNote, StringComparison.OrdinalIgnoreCase);

        layer.SetSolidSource(8, 8, 11, 22, 33);
        Assert.True(layer.HasLiveCapture);
        Assert.False(layer.IsDeviceStub);
        Assert.DoesNotContain("placeholder", layer.HonestyNote, StringComparison.OrdinalIgnoreCase);
    }
}
