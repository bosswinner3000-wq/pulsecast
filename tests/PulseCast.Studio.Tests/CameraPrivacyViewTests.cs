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
    public void OnlyCaptureCard_CanBePickedOnAFreshProfile() => Run(rig =>
    {
        var devices = new SimulatedCameraDeviceEnumerator();
        devices.Add(SimulatedCameraDeviceEnumerator.CreateDemo().Enumerate().First(d => d.Kind == CameraDeviceKind.CaptureCard));
        var service = WithCameras(new CameraDeviceHub(devices, new SimulatedCameraHotPlugWatcher()));
        var s = rig.Open(service: service).SourcePanel;
        s.Layout = NamedLayoutCatalog.Get(NamedLayoutKind.Camera);
        s.Camera = s.Cameras[1];
        Assert.Equal(s.Cameras[1].Item.Id, Assert.Single(service.Layers.Layers).BoundDeviceId);
    });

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
    public void CameraQuality_KeepsAHiddenPhoneHidden_WhenItsModesArrivedLate() => Run(rig =>
    {
        var devices = SimulatedCameraDeviceEnumerator.CreateDemo();
        var phone = devices.Enumerate().First(d => d.Kind == CameraDeviceKind.Phone);
        devices.Add(phone with { Modes = [] });
        var hub = new CameraDeviceHub(devices, new SimulatedCameraHotPlugWatcher());
        var service = WithCameras(hub);
        var s = rig.Open(service: service).SourcePanel;
        s.Layout = NamedLayoutCatalog.Get(NamedLayoutKind.ScreenAndCamera);
        var layer = service.Layers.AddFromSource(SourceKind.YourPhone);
        s.Camera = s.Cameras.First(c => c.Item.Id == phone.Id);
        service.Layers.SetVisible(layer.Id, false);
        devices.Add(phone);
        Refresh(hub);
        Rig.Until(() => s.HasCameraModes);
        Assert.Null(layer.BoundModeKey);

        var other = s.CameraModes.First(m => m != s.CameraMode);
        s.CameraMode = other;
        Assert.Equal(other.Item.Mode!.IdentityKey, layer.BoundModeKey);
        Assert.False(layer.Visible);
    });

    [Fact]
    public void VerticalCameraCrop_EditsTheSelectedOrVisibleCamera() => Run(rig =>
    {
        var service = Demo();
        var s = rig.Open(service: service).SourcePanel;
        var image = service.Layers.AddFromCatalog(PreviewLayerKind.Image);
        s.Layout = NamedLayoutCatalog.Get(NamedLayoutKind.Camera);
        s.EditVertical = true;
        var first = service.Layers.Layers.First(l => l.Kind == PreviewLayerKind.CameraStub);
        var second = service.Layers.AddFromCatalog(PreviewLayerKind.CameraStub);
        Assert.Same(image, s.HitLayer(0.2f, 0.15f));

        service.Layers.Select(second.Id);
        s.Crop[0].Value = 20;
        Assert.Equal(0.2f, s.CropOf(second).Left, 3);
        Assert.Equal(0f, s.CropOf(first).Left);

        service.Layers.SetVisible(first.Id, false);
        service.Layers.Select(image.Id);
        Assert.Equal(20, Math.Round(s.Crop[0].Value));
        s.Crop[0].Value = 30;
        Assert.Equal(0.3f, s.CropOf(second).Left, 3);
        Assert.Equal(0f, s.CropOf(first).Left);
    });

    [Fact]
    public void VerticalCameraCrop_EditsTheDeviceStandingInForTheCamera() => Run(rig =>
    {
        var service = Demo();
        var s = rig.Open(service: service).SourcePanel;
        s.Layout = NamedLayoutCatalog.Get(NamedLayoutKind.Camera);
        s.EditVertical = true;
        s.Add(SourceKind.CaptureCard);
        s.Camera = s.Cameras[0];
        s.Camera = s.Cameras.First(c => c.Item.Id == "sim-uvc-camlink");
        var own = service.Layers.Layers.Single(l => l.Kind == PreviewLayerKind.CaptureCardStub);
        var slot = service.Layers.Layers.Single(l => l.Kind == PreviewLayerKind.CameraStub);
        Assert.Equal((0f, 0f, 1f, 1f), s.BoxOf(own));

        service.Layers.Select(slot.Id);
        s.Crop[0].Value = 20;
        Assert.Equal(0.2f, s.CropOf(own).Left, 3);
        Assert.Equal(0f, s.CropOf(slot).Left);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ClickingTheStandIn_SkipsTheEmptyCameraSlot(bool vertical) => Run(rig =>
    {
        var devices = new SimulatedCameraDeviceEnumerator();
        devices.Add(SimulatedCameraDeviceEnumerator.CreateDemo().Enumerate().First(d => d.Kind == CameraDeviceKind.Phone));
        var service = WithCameras(new CameraDeviceHub(devices, new SimulatedCameraHotPlugWatcher()));
        var s = rig.Open(service: service).SourcePanel;
        s.UseMyPhone.Execute(null);
        s.Layout = NamedLayoutCatalog.Get(NamedLayoutKind.Camera);
        s.EditVertical = vertical;
        var own = service.Layers.Layers[0];
        Assert.Equal(PreviewLayerKind.PhoneStub, own.Kind);
        Assert.Equal(PreviewLayerKind.CameraStub, service.Layers.Selected!.Kind);
        var b = s.BoxOf(own);
        Assert.Same(own, s.HitLayer(b.X + b.Width / 2, b.Y + b.Height / 2));
        Assert.Equal(PreviewLayerHitTest.Handle.None, s.HitBox(service.Layers.Selected!, 0f, 0f));
    });

    [Fact]
    public void IdleVerticalPreview_PaintsTheCameraBehindOverlays() => Run(rig =>
    {
        var service = Demo();
        var s = rig.Open(service: service).SourcePanel;
        s.Add(SourceKind.Text);
        s.Layout = NamedLayoutCatalog.Get(NamedLayoutKind.Camera);
        var (text, camera) = (service.Layers.Layers[0], service.Layers.Layers[1]);
        Assert.Equal([text, camera], s.PaintOrder());
        s.EditVertical = true;
        Assert.Equal([camera, text], s.PaintOrder());
        s.Layout = NamedLayoutCatalog.Get(NamedLayoutKind.ScreenAndCamera);
        Assert.Equal([text, camera], s.PaintOrder());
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
