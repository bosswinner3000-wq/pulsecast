using PulseCast.App.Capture;
using PulseCast.App.Capture.Camera;
using PulseCast.App.Services;
using Xunit;
using static PulseCast.Studio.Tests.Ported;

namespace PulseCast.Studio.Tests;

[Collection("WPF")]
public class CameraPrivacyViewTests
{
    private static StreamService Demo() =>
        WithCameras(new CameraDeviceHub(SimulatedCameraDeviceEnumerator.CreateDemo(), new SimulatedCameraHotPlugWatcher()));

    [Fact]
    public void CameraQuality_KeepsAHiddenCameraHidden() => Run(rig =>
    {
        var service = Demo();
        var s = rig.Open(service: service).SourcePanel;
        s.Layout = NamedLayoutCatalog.Get(NamedLayoutKind.ScreenAndCamera);
        var layer = Assert.Single(service.Layers.Layers);
        s.IsLayerVisible = false;
        var other = s.CameraModes.First(m => m != s.CameraMode);
        s.CameraMode = other;
        Assert.Equal(other.Item.Mode!.IdentityKey, layer.BoundModeKey);
        Assert.False(layer.Visible);
    });

    [Fact]
    public void VerticalCameraLayout_WaitsForShowThisNow_AndKeepsTheArrangement() => Run(rig =>
    {
        var vm = rig.OpenReady();
        var s = vm.SourcePanel;
        s.Layout = NamedLayoutCatalog.Get(NamedLayoutKind.ScreenAndCamera);
        s.EditVertical = true;
        var layer = rig.Service.Layers.Layers.First(l => l.Kind == PreviewLayerKind.CameraStub);
        rig.Service.Layers.Select(layer.Id);
        s.Placement[2].Value = 50;
        s.Crop[0].Value = 10;
        var arranged = s.BoxOf(layer);

        vm.IsStudioModeOn = true;
        vm.UpNext.Next = NamedLayoutCatalog.Get(NamedLayoutKind.Camera);
        Assert.Equal(arranged, s.BoxOf(layer));
        vm.ShowThisNow.Execute(null);
        Assert.Equal((0f, 0f, 1f, 1f), s.BoxOf(layer));

        s.Crop[1].Value = 20;
        Assert.Equal(0.2f, s.CropOf(layer).Top, 3);
        Assert.Equal(0f, rig.Service.Vertical.CropTop);

        vm.UpNext.Next = NamedLayoutCatalog.Get(NamedLayoutKind.ScreenAndCamera);
        Assert.Equal((0f, 0f, 1f, 1f), s.BoxOf(layer));
        vm.ShowThisNow.Execute(null);
        Assert.Equal(arranged, s.BoxOf(layer));
        Assert.Equal(10, Math.Round(s.Crop[0].Value));
    });
}
