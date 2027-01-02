using PulseCast.App.Capture;
using PulseCast.App.Capture.Camera;
using PulseCast.App.Services;
using Xunit;

namespace PulseCast.App.Tests;

[Collection("PulseCastConfigFile")]
public class CameraLayoutControllerTests : IAsyncLifetime
{
    private const string Webcam = "sim-uvc-webcam";
    private const string Phone = "sim-phone-pixel-uvc";

    private readonly SimulatedCameraDeviceEnumerator _devices = SimulatedCameraDeviceEnumerator.CreateDemo();
    private readonly CameraDeviceHub _hub;
    private readonly StreamService _service;
    private readonly CameraLayoutController _controller;

    public CameraLayoutControllerTests()
    {
        _hub = new CameraDeviceHub(_devices, new SimulatedCameraHotPlugWatcher());
        _service = new StreamService(_ => throw new InvalidOperationException("No FFmpeg in this test."), _hub);
        _controller = new CameraLayoutController(_service);
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await _service.DisposeAsync();

    [Fact]
    public void ChooseLayout_AppliesDirectly_OrStagesInStudioMode()
    {
        var camera = NamedLayoutCatalog.Get(NamedLayoutKind.Camera);
        var screen = NamedLayoutCatalog.Get(NamedLayoutKind.Screen);

        Assert.False(_controller.ChooseLayout(camera, studioModeOn: false));
        Assert.Equal(NamedLayoutKind.Camera, _service.Layouts.Current);
        Assert.Equal(_service.Layouts.HonestyNote, _controller.LayoutNote);

        _controller.ApplyStudioMode(true, null, camera);
        Assert.True(_service.Studio.IsEnabled);
        Assert.Equal("Studio Preview: layout:" + camera.DisplayName, _controller.StudioPreviewText);
        Assert.True(_controller.ChooseLayout(screen, studioModeOn: true));
        Assert.Equal("layout:" + screen.DisplayName, _service.Studio.PreviewLook);
        Assert.Equal(NamedLayoutKind.Camera, _service.Layouts.Current);

        _controller.ApplyStudioMode(false, null, screen);
        Assert.False(_service.Studio.IsEnabled);
        Assert.Equal("Studio Preview: —", _controller.StudioPreviewText);
    }

    [Fact]
    public void VerticalNote_IsEmptyWhenOff()
    {
        Assert.Empty(CameraLayoutController.VerticalNote(false));
        Assert.Contains(VerticalCanvas.RecordingHonesty, CameraLayoutController.VerticalNote(true));
    }

    [Fact]
    public void ListDevices_LabelsKinds_AndKeepsPreviousChoice()
    {
        var first = _controller.ListDevices(null);
        Assert.Null(first.Items[0].Id);
        Assert.Equal(1, first.SelectedIndex);
        Assert.Equal("Logitech C920", first.Items[1].ToString());
        var phone = first.Items.Single(i => i.Id == Phone);
        Assert.Equal("Pixel 8 Android Webcam · phone", phone.Label);

        var kept = _controller.ListDevices(phone);
        Assert.Equal(Phone, kept.Items[kept.SelectedIndex].Id);
        Assert.Equal(0, _controller.ListDevices(first.Items[0]).SelectedIndex);
    }

    [Fact(Timeout = 20000)]
    public async Task ListDevices_SelectsFirstCameraAfterBackgroundListing()
    {
        using var gate = new ManualResetEventSlim();
        var enumerator = new CameraListingTests.ScriptedEnumerator(() => gate.Wait(TimeSpan.FromSeconds(10)));
        var hub = new CameraDeviceHub(enumerator, new SimulatedCameraHotPlugWatcher(), null, TimeSpan.Zero);
        await using var service = new StreamService(_ => throw new InvalidOperationException("No FFmpeg in this test."), hub);
        var controller = new CameraLayoutController(service);

        var waiting = controller.ListDevices(null);
        var placeholder = Assert.Single(waiting.Items);
        Assert.True(controller.ListDevices(placeholder).Items[0].AwaitingDevices);

        gate.Set();
        await hub.InitialListing.WaitAsync(TimeSpan.FromSeconds(10));

        var listed = controller.ListDevices(placeholder);
        Assert.Equal("cam", listed.Items[listed.SelectedIndex].Id);
        Assert.Equal(0, controller.ListDevices(listed.Items[0]).SelectedIndex);
    }

    [Fact]
    public void ListModes_GivesCollidingModesDistinctLabels_AndKeepsTheChoice()
    {
        var fractional = new CameraCaptureMode(1920, 1080, 30, "MJPG", 30000, 1001);
        var exact = new CameraCaptureMode(1920, 1080, 30, "MJPG", 30, 1);
        var raw = new CameraCaptureMode(1920, 1080, 30, "YUY2", 30, 1);
        _devices.Add(CameraListingTests.Device(fractional, exact, raw));
        _hub.Refresh();

        _controller.ApplyCamera("cam", raw);
        var modes = _controller.ListModes("cam");

        Assert.Equal(3, modes.Items.Select(i => i.Label).Distinct().Count());
        Assert.Equal(raw, modes.Items[modes.SelectedIndex].Mode);
    }

    [Fact]
    public void ApplyCamera_RemembersMode_AndReappliesCameraLayouts()
    {
        Assert.Null(Assert.Single(_controller.ListModes(null).Items).Mode);

        var modes = _controller.ListModes(Webcam);
        var chosen = modes.Items.Count - 1 == modes.SelectedIndex ? 0 : modes.Items.Count - 1;
        var mode = modes.Items[chosen].Mode!;

        _service.Layouts.Apply(NamedLayoutKind.Screen);
        Assert.False(_controller.ApplyCamera(Webcam, mode));
        Assert.Equal(Webcam, _service.Layouts.PreferredWebcamId);
        Assert.Equal(chosen, _controller.ListModes(Webcam).SelectedIndex);

        _service.Layouts.Apply(NamedLayoutKind.ScreenAndCamera);
        Assert.True(_controller.ApplyCamera(Webcam, mode));
        Assert.Contains(_service.Layers.Layers, l => l.BoundDeviceId == Webcam);

        _controller.ApplyCamera(null, null);
        Assert.True(_service.Layouts.CameraExplicitlyUnbound);
        Assert.Null(_service.Layouts.PreferredWebcamId);
    }

    [Fact]
    public void DescribeCamera_IsHonestAboutMissingAndIdleCapture()
    {
        Assert.Contains("Plug in a UVC webcam", _controller.DescribeCamera(null, null));
        Assert.StartsWith("Logitech C920 — listed by plain name;", _controller.DescribeCamera(Webcam, null));
    }

    [Fact]
    public void UseMyPhone_SelectsAndBinds_AndRespectsExplicitUnbind()
    {
        Assert.Equal(SourceCatalog.PhoneWaitingHonesty, _controller.DescribePhone());

        string? selected = null;
        var view = _controller.UseMyPhone(id => selected = id);
        Assert.Equal(Phone, selected);
        Assert.StartsWith("Pixel 8 Android Webcam selected", view.PairingText);
        Assert.StartsWith("Use my phone — Pixel 8 Android Webcam", view.Activity);
        var layer = Assert.Single(_service.Layers.Layers, l => l.Kind == PreviewLayerKind.PhoneStub);
        Assert.Equal(Phone, layer.BoundDeviceId);
        Assert.NotEqual(SourceCatalog.PhoneWaitingHonesty, _controller.DescribePhone());

        _controller.ApplyCamera(null, null);
        _controller.RefreshPhoneBindings();
        Assert.False(layer.IsBoundToDevice);

        _devices.Remove(Phone);
        _hub.Refresh();
        _service.PhoneCamera = new PulseCast.App.Capture.Phone.PhoneCameraHost(
            new PulseCast.App.Capture.Phone.PhoneCameraFeed(), _hub, findAddress: () => null);
        view = _controller.UseMyPhone(_ => Assert.Fail("No phone is listed."));
        const string expected = "Connect this PC to Wi-Fi or your home network, then click Use my phone again.";
        Assert.Equal(expected, view.Activity);
        Assert.Equal(expected + " " + SourceCatalog.PhoneBrowserPairingOffHonesty, view.PairingText);
    }
}
