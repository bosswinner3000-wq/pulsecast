using PulseCast.App.Capture;
using PulseCast.App.Capture.Camera;
using PulseCast.App.Capture.Phone;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Milestone 3.3 review: phone unbind survives webcam selection and hot-plug.</summary>
public class PhoneLayerBindingTests
{
    [Fact]
    public void Refresh_DoesNotRebind_WhenPhoneWasExplicitlyUnbound()
    {
        var graph = new PreviewLayerGraph();
        using var hub = new CameraDeviceHub(
            SimulatedCameraDeviceEnumerator.CreateDemo(),
            new SimulatedCameraHotPlugWatcher());
        var phone = graph.AddFromSource(SourceKind.YourPhone);
        Assert.True(CameraLayerBinder.TryBindFromHub(phone, hub, CameraDeviceKind.Phone));
        Assert.True(phone.IsBoundToDevice);

        CameraLayerBinder.ApplyPickerSelection(graph, device: null);
        Assert.False(phone.IsBoundToDevice);

        PhoneLayerBinding.Refresh(graph, hub, phoneLayersExplicitlyUnbound: true);

        Assert.False(phone.IsBoundToDevice);
        Assert.Equal("Your phone", phone.DisplayName);
        Assert.True(phone.IsDeviceStub);
    }

    [Fact]
    public void Refresh_UnbindsPhone_WhenBoundDeviceHotUnplugs()
    {
        var enumerator = SimulatedCameraDeviceEnumerator.CreateDemo();
        using var watcher = new SimulatedCameraHotPlugWatcher();
        using var hub = new CameraDeviceHub(enumerator, watcher);
        var graph = new PreviewLayerGraph();
        var phone = graph.AddFromSource(SourceKind.YourPhone);
        Assert.True(CameraLayerBinder.TryBindFromHub(phone, hub, CameraDeviceKind.Phone));
        phone.SetSolidSource(4, 4, 1, 2, 3);
        Assert.True(phone.HasLiveCapture);

        enumerator.Remove("sim-phone-pixel-uvc");
        watcher.NotifyDevicesChanged();
        PhoneLayerBinding.Refresh(graph, hub, phoneLayersExplicitlyUnbound: false);

        Assert.False(phone.IsBoundToDevice);
        Assert.False(phone.HasLiveCapture);
        Assert.Equal("Your phone", phone.DisplayName);
        Assert.True(phone.IsDeviceStub);
    }
}
