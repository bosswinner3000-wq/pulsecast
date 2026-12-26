using PulseCast.App.Capture;
using PulseCast.App.Capture.Camera;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Milestone 3.2: wire cameras into 3.1 layouts / source layers by plain name.</summary>
public class CameraLayoutBindingTests
{
    [Fact]
    public void Bind_SetsPlainDeviceNameAndReportedMode_OnCameraLayer()
    {
        var graph = new PreviewLayerGraph();
        var layer = graph.AddFromCatalog(PreviewLayerKind.CameraStub);
        var device = SimulatedCameraDeviceEnumerator.CreateDemo()
            .Enumerate()
            .Single(d => d.Kind == CameraDeviceKind.Webcam);

        var mode = CameraCaptureMode.AutoPick(device.Modes);
        CameraLayerBinder.Bind(layer, device, mode);

        Assert.Equal("Logitech C920", layer.DisplayName);
        Assert.Equal(device.Id, layer.BoundDeviceId);
        Assert.Equal(mode.DisplayLabel, layer.BoundModeLabel);
        Assert.True(layer.IsDeviceStub);
        Assert.Contains("Logitech C920", layer.HonestyNote, StringComparison.Ordinal);
        Assert.Contains(PreviewLayer.PreviewCaptureInactiveHonesty, layer.HonestyNote, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("placeholder", layer.HonestyNote, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Layout_ScreenAndCamera_UsesLiveDeviceName_WhenHubHasWebcam()
    {
        var graph = new PreviewLayerGraph();
        using var hub = new CameraDeviceHub(
            SimulatedCameraDeviceEnumerator.CreateDemo(),
            new SimulatedCameraHotPlugWatcher());
        var session = new LayoutSession(graph, hub);

        session.Apply(NamedLayoutKind.ScreenAndCamera);

        var camera = Assert.Single(graph.Layers, l => l.Kind == PreviewLayerKind.CameraStub);
        Assert.True(camera.Visible);
        Assert.Equal("Logitech C920", camera.DisplayName);
        Assert.True(camera.IsBoundToDevice);
        Assert.True(camera.IsDeviceStub);
        Assert.DoesNotContain("deferred", session.HonestyNote, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Logitech C920", session.HonestyNote, StringComparison.Ordinal);
        Assert.Contains(PreviewLayer.PreviewCaptureInactiveHonesty, session.HonestyNote, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Layout_Camera_WaitsHonestly_WhenNoDeviceConnected()
    {
        var graph = new PreviewLayerGraph();
        using var hub = new CameraDeviceHub(
            new SimulatedCameraDeviceEnumerator(),
            new SimulatedCameraHotPlugWatcher());
        var session = new LayoutSession(graph, hub);

        session.Apply(NamedLayoutKind.Camera);

        var camera = Assert.Single(graph.Layers, l => l.Kind == PreviewLayerKind.CameraStub);
        Assert.True(camera.Visible);
        Assert.True(camera.IsDeviceStub);
        Assert.Contains("plug in", session.HonestyNote, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SourceCatalog_CameraCardVirtualPhone_AreLiveDevicePaths()
    {
        Assert.False(SourceCatalog.Get(SourceKind.YourCamera).IsStub);
        Assert.False(SourceCatalog.Get(SourceKind.CaptureCard).IsStub);
        Assert.False(SourceCatalog.Get(SourceKind.VirtualCamera).IsStub);
        Assert.False(SourceCatalog.Get(SourceKind.YourPhone).IsStub);
        Assert.Contains("Use my phone", SourceCatalog.Get(SourceKind.YourPhone).HonestyNote, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("placeholder", SourceCatalog.Get(SourceKind.YourPhone).HonestyNote, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("UVC", SourceCatalog.Get(SourceKind.YourCamera).HonestyNote, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("placeholder", SourceCatalog.Get(SourceKind.YourCamera).HonestyNote, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("vendor", SourceCatalog.Get(SourceKind.CaptureCard).HonestyNote, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Binder_CaptureCard_UsesCardModes_AndVendorHonestyWhenNonUvc()
    {
        var graph = new PreviewLayerGraph();
        var layer = graph.AddFromCatalog(PreviewLayerKind.CaptureCardStub);
        var proprietary = SimulatedCameraDeviceEnumerator.CreateDemo()
            .Enumerate()
            .Single(d => !d.IsUvcClassCompliant);

        CameraLayerBinder.Bind(layer, proprietary, CameraCaptureMode.AutoPick(proprietary.Modes));

        Assert.Equal(proprietary.PlainName, layer.DisplayName);
        Assert.Contains("vendor", layer.HonestyNote, StringComparison.OrdinalIgnoreCase);
        Assert.True(layer.IsDeviceStub);
        Assert.Contains(PreviewLayer.PreviewCaptureInactiveHonesty, layer.HonestyNote, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AddFromSource_BindsMatchingDeviceKind_FromHub()
    {
        var graph = new PreviewLayerGraph();
        using var hub = new CameraDeviceHub(
            SimulatedCameraDeviceEnumerator.CreateDemo(),
            new SimulatedCameraHotPlugWatcher());

        var layer = graph.AddFromSource(SourceKind.CaptureCard);
        CameraLayerBinder.TryBindFromHub(layer, hub, CameraDeviceKind.CaptureCard);

        Assert.Equal("Elgato Cam Link 4K", layer.DisplayName);
        Assert.Equal("1080p · 30 fps", layer.BoundModeLabel);
    }
}
