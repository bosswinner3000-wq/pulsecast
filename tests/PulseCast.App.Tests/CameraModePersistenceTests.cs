using System.Drawing;
using PulseCast.App.Capture;
using PulseCast.App.Capture.Camera;
using PulseCast.App.Services;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Milestone 3.2 review: chosen camera mode survives layout apply and device-list refresh.</summary>
[Collection("PulseCastConfigFile")]
public class CameraModePersistenceTests
{
    [Fact]
    public void LayoutApply_KeepsRememberedMode_WhenDeviceStillReportsIt()
    {
        var enumerator = SimulatedCameraDeviceEnumerator.CreateDemo();
        using var hub = new CameraDeviceHub(enumerator, new SimulatedCameraHotPlugWatcher());
        var graph = new PreviewLayerGraph();
        var session = new LayoutSession(graph, hub);
        session.Apply(NamedLayoutKind.Camera);

        var camera = Assert.Single(graph.Layers, l => l.Kind == PreviewLayerKind.CameraStub);
        var device = hub.OfKind(CameraDeviceKind.Webcam).Single();
        var chosen = device.Modes.Single(m => m.Width == 1280 && m.Height == 720);
        session.PreferredWebcamId = device.Id;
        session.RememberCameraMode(device.Id, chosen.DisplayLabel);
        CameraLayerBinder.BindListedDevice(camera, device, chosen);

        session.Apply(NamedLayoutKind.ScreenAndCamera);
        session.Apply(NamedLayoutKind.Camera);

        Assert.Equal(chosen.DisplayLabel, camera.BoundModeLabel);
        Assert.Equal(device.Id, camera.BoundDeviceId);
    }

    [Fact]
    public void HotPlugRefresh_KeepsRememberedMode_OnLayoutRebind()
    {
        var enumerator = SimulatedCameraDeviceEnumerator.CreateDemo();
        var watcher = new SimulatedCameraHotPlugWatcher();
        using var hub = new CameraDeviceHub(enumerator, watcher);
        var graph = new PreviewLayerGraph();
        var session = new LayoutSession(graph, hub);
        session.Apply(NamedLayoutKind.Camera);

        var camera = Assert.Single(graph.Layers, l => l.Kind == PreviewLayerKind.CameraStub);
        var device = hub.OfKind(CameraDeviceKind.Webcam).Single();
        var chosen = device.Modes.Single(m => m.FramesPerSecond == 30 && m.Width == 640);
        session.PreferredWebcamId = device.Id;
        session.RememberCameraMode(device.Id, chosen.DisplayLabel);
        CameraLayerBinder.BindListedDevice(camera, device, chosen);

        watcher.NotifyDevicesChanged();

        Assert.Equal(chosen.DisplayLabel, camera.BoundModeLabel);
        Assert.Equal("Logitech C920", camera.DisplayName);
    }
}
