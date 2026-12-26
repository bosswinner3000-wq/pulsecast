using PulseCast.App.Capture;
using PulseCast.App.Capture.Camera;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>
/// Milestone 3.2 review: listed Windows cameras stay placeholders until frames
/// arrive; CAMERA picker keeps empty-mode device ids and (none) unbinds.
/// </summary>
public class CameraPickerHonestyTests
{
    [Fact]
    public void BoundDeviceWithoutFrames_StaysPlaceholder_WithInactiveCaptureCopy()
    {
        var layer = PreviewLayer.CreateDefault(PreviewLayerKind.CameraStub);
        var device = EmptyModeDevice("win-cam-1", "Integrated Webcam", CameraDeviceKind.Webcam);

        CameraLayerBinder.BindListedDevice(layer, device);

        Assert.True(layer.IsBoundToDevice);
        Assert.False(layer.HasLiveCapture);
        Assert.True(layer.IsDeviceStub);
        Assert.True(layer.IsCameraStub);
        Assert.Contains("Integrated Webcam", layer.HonestyNote, StringComparison.Ordinal);
        Assert.Contains(PreviewLayer.PreviewCaptureInactiveHonesty, layer.HonestyNote, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("placeholder", layer.HonestyNote, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BoundDeviceWithPumpedFrames_IsLive_NotPlaceholder()
    {
        var layer = PreviewLayer.CreateDefault(PreviewLayerKind.CameraStub);
        var device = SimulatedCameraDeviceEnumerator.CreateDemo()
            .Enumerate()
            .Single(d => d.Kind == CameraDeviceKind.Webcam);
        CameraLayerBinder.BindListedDevice(layer, device);
        layer.SetSolidSource(8, 8, 11, 22, 33);

        Assert.True(layer.HasLiveCapture);
        Assert.False(layer.IsDeviceStub);
        Assert.False(layer.IsCameraStub);
        Assert.Contains("Logitech C920", layer.HonestyNote, StringComparison.Ordinal);
        Assert.DoesNotContain("placeholder", layer.HonestyNote, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void CaptureCardSwitch_PreservesChosenId_WhenModeListsAreEmpty()
    {
        var graph = new PreviewLayerGraph();
        var layer = graph.AddFromCatalog(PreviewLayerKind.CaptureCardStub);
        var first = EmptyModeDevice("card-a", "HDMI Dongle A", CameraDeviceKind.CaptureCard);
        var second = EmptyModeDevice("card-b", "HDMI Dongle B", CameraDeviceKind.CaptureCard);

        CameraLayerBinder.ApplyPickerSelection(graph, first);
        Assert.Equal("card-a", layer.BoundDeviceId);
        Assert.Equal("HDMI Dongle A", layer.DisplayName);

        CameraLayerBinder.ApplyPickerSelection(graph, second);
        Assert.Equal("card-b", layer.BoundDeviceId);
        Assert.Equal("HDMI Dongle B", layer.DisplayName);
        Assert.True(layer.IsDeviceStub);
        Assert.Contains("placeholder", layer.HonestyNote, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void PickerNone_UnbindsExistingCameraAndCaptureCardLayers()
    {
        var graph = new PreviewLayerGraph();
        var camera = graph.AddFromCatalog(PreviewLayerKind.CameraStub);
        var card = graph.AddFromCatalog(PreviewLayerKind.CaptureCardStub);
        CameraLayerBinder.BindListedDevice(
            camera,
            EmptyModeDevice("win-cam-1", "Integrated Webcam", CameraDeviceKind.Webcam));
        CameraLayerBinder.BindListedDevice(
            card,
            EmptyModeDevice("card-a", "HDMI Dongle A", CameraDeviceKind.CaptureCard));
        camera.SetSolidSource(4, 4, 1, 2, 3);

        CameraLayerBinder.ApplyPickerSelection(graph, device: null);

        Assert.False(camera.IsBoundToDevice);
        Assert.False(card.IsBoundToDevice);
        Assert.False(camera.HasLiveCapture);
        Assert.Equal("Your camera", camera.DisplayName);
        Assert.Equal("Capture card", card.DisplayName);
        Assert.True(camera.IsDeviceStub);
        Assert.True(card.IsDeviceStub);
    }

    [Fact]
    public void PickerNone_UnbindsExistingPhoneLayers()
    {
        var graph = new PreviewLayerGraph();
        var phone = graph.AddFromCatalog(PreviewLayerKind.PhoneStub);
        CameraLayerBinder.BindListedDevice(
            phone,
            EmptyModeDevice("phone-a", "Pixel 8 Android Webcam", CameraDeviceKind.Phone));
        phone.SetSolidSource(4, 4, 1, 2, 3);

        CameraLayerBinder.ApplyPickerSelection(graph, device: null);

        Assert.False(phone.IsBoundToDevice);
        Assert.False(phone.HasLiveCapture);
        Assert.Equal("Your phone", phone.DisplayName);
        Assert.True(phone.IsDeviceStub);
    }

    [Fact]
    public void PhoneSwitch_PreservesChosenId_WhenModeListsAreEmpty()
    {
        var graph = new PreviewLayerGraph();
        var layer = graph.AddFromCatalog(PreviewLayerKind.PhoneStub);
        var first = EmptyModeDevice("phone-a", "Pixel 8 Android Webcam", CameraDeviceKind.Phone);
        var second = EmptyModeDevice("phone-b", "Galaxy Phone Link Camera", CameraDeviceKind.Phone);

        CameraLayerBinder.ApplyPickerSelection(graph, first);
        Assert.Equal("phone-a", layer.BoundDeviceId);
        Assert.Equal("Pixel 8 Android Webcam", layer.DisplayName);

        CameraLayerBinder.ApplyPickerSelection(graph, second);
        Assert.Equal("phone-b", layer.BoundDeviceId);
        Assert.Equal("Galaxy Phone Link Camera", layer.DisplayName);
        Assert.True(layer.IsDeviceStub);
        Assert.Contains("placeholder", layer.HonestyNote, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Layout_ExplicitNone_DoesNotRebindFirstWebcam()
    {
        var graph = new PreviewLayerGraph();
        using var hub = new CameraDeviceHub(
            SimulatedCameraDeviceEnumerator.CreateDemo(),
            new SimulatedCameraHotPlugWatcher());
        var session = new LayoutSession(graph, hub);
        session.Apply(NamedLayoutKind.Camera);
        var camera = Assert.Single(graph.Layers, l => l.Kind == PreviewLayerKind.CameraStub);
        Assert.True(camera.IsBoundToDevice);

        session.CameraExplicitlyUnbound = true;
        session.PreferredWebcamId = null;
        CameraLayerBinder.ApplyPickerSelection(graph, device: null);
        session.Apply(NamedLayoutKind.Camera);

        Assert.False(camera.IsBoundToDevice);
        Assert.Equal("Your camera", camera.DisplayName);
        Assert.Contains("plug in", session.HonestyNote, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Layout_EmptyModeWindowsCamera_HonestyIsPlaceholder()
    {
        var enumerator = new SimulatedCameraDeviceEnumerator();
        enumerator.Add(EmptyModeDevice("win-cam-1", "Integrated Webcam", CameraDeviceKind.Webcam));
        using var hub = new CameraDeviceHub(enumerator, new SimulatedCameraHotPlugWatcher());
        var graph = new PreviewLayerGraph();
        var session = new LayoutSession(graph, hub);

        session.Apply(NamedLayoutKind.Camera);

        var camera = Assert.Single(graph.Layers, l => l.Kind == PreviewLayerKind.CameraStub);
        Assert.Equal("Integrated Webcam", camera.DisplayName);
        Assert.True(camera.IsBoundToDevice);
        Assert.True(camera.IsDeviceStub);
        Assert.Contains("Integrated Webcam", session.HonestyNote, StringComparison.Ordinal);
        Assert.Contains("placeholder", session.HonestyNote, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(PreviewLayer.PreviewCaptureInactiveHonesty, session.HonestyNote, StringComparison.OrdinalIgnoreCase);
    }

    private static CameraDeviceInfo EmptyModeDevice(string id, string name, CameraDeviceKind kind) =>
        new(id, name, kind, IsUvcClassCompliant: true, Modes: Array.Empty<CameraCaptureMode>(), VendorHonestyNote: string.Empty);
}
