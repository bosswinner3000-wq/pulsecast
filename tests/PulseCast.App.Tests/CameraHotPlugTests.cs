using PulseCast.App.Capture.Camera;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Milestone 3.2: hot-plug adds/removes devices by plain name.</summary>
public class CameraHotPlugTests
{
    [Fact]
    public void Hub_Refresh_SurfacesEnumeratorDevices()
    {
        var enumerator = SimulatedCameraDeviceEnumerator.CreateDemo();
        using var watcher = new SimulatedCameraHotPlugWatcher();
        using var hub = new CameraDeviceHub(enumerator, watcher);

        Assert.True(hub.Devices.Count >= 3);
        Assert.Contains(hub.Devices, d => d.PlainName == "Logitech C920");
        Assert.Contains("sim", hub.BackendDescription, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void HotPlug_ArriveAndRemove_RaisesChanged_AndUpdatesList()
    {
        var enumerator = new SimulatedCameraDeviceEnumerator();
        using var watcher = new SimulatedCameraHotPlugWatcher();
        using var hub = new CameraDeviceHub(enumerator, watcher);
        Assert.Empty(hub.Devices);

        var changed = 0;
        hub.Changed += () => changed++;

        var cam = new CameraDeviceInfo(
            "sim-cam-1",
            "Acme UVC Webcam",
            CameraDeviceKind.Webcam,
            IsUvcClassCompliant: true,
            Modes: new[] { new CameraCaptureMode(1280, 720, 30, "MJPG") },
            VendorHonestyNote: string.Empty);

        enumerator.Add(cam);
        watcher.NotifyDevicesChanged();

        Assert.Equal(1, changed);
        Assert.Single(hub.Devices);
        Assert.Equal("Acme UVC Webcam", hub.Devices[0].PlainName);

        enumerator.Remove(cam.Id);
        watcher.NotifyDevicesChanged();

        Assert.Equal(2, changed);
        Assert.Empty(hub.Devices);
    }

    [Fact]
    public void Hub_OfKind_FiltersWebcamCaptureCardVirtual()
    {
        var enumerator = SimulatedCameraDeviceEnumerator.CreateDemo();
        using var hub = new CameraDeviceHub(enumerator, new SimulatedCameraHotPlugWatcher());

        Assert.All(hub.OfKind(CameraDeviceKind.Webcam), d => Assert.Equal(CameraDeviceKind.Webcam, d.Kind));
        Assert.All(hub.OfKind(CameraDeviceKind.CaptureCard), d => Assert.Equal(CameraDeviceKind.CaptureCard, d.Kind));
        Assert.All(hub.OfKind(CameraDeviceKind.VirtualCamera), d => Assert.Equal(CameraDeviceKind.VirtualCamera, d.Kind));
    }

    [Fact]
    public void WindowsEnumerator_Describe_IsHonestWhenUnavailable()
    {
        var enumerator = new WindowsCameraDeviceEnumerator();
        var description = enumerator.BackendDescription;
        Assert.False(string.IsNullOrWhiteSpace(description));
        Assert.True(
            description.Contains("Media Foundation", StringComparison.OrdinalIgnoreCase)
            || description.Contains("Windows.Media.Capture", StringComparison.OrdinalIgnoreCase)
            || description.Contains("not Windows", StringComparison.OrdinalIgnoreCase)
            || description.Contains("unavailable", StringComparison.OrdinalIgnoreCase));

        // Must not throw on Linux / Session 0 / missing MF.
        var _ = enumerator.Enumerate();
    }
}
