using System.Net;
using System.Windows;
using PulseCast.App.Capture;
using PulseCast.App.Capture.Camera;
using PulseCast.App.Capture.Phone;
using PulseCast.App.Services;
using PulseCast.Studio.ViewModels;
using Xunit;
using static PulseCast.Studio.Tests.Ported;

namespace PulseCast.Studio.Tests;

/// <summary>Camera, phone, layout, and vertical editing regressions.</summary>
[Collection("WPF")]
public class PortedSourcesTests
{
    private static (SimulatedCameraDeviceEnumerator Devices, CameraDeviceHub Hub, StreamService Service) Demo()
    {
        var devices = SimulatedCameraDeviceEnumerator.CreateDemo();
        var hub = new CameraDeviceHub(devices, new SimulatedCameraHotPlugWatcher());
        return (devices, hub, WithCameras(hub));
    }

    private static NamedLayoutCatalog.Entry L(NamedLayoutKind kind) => NamedLayoutCatalog.Get(kind);

    private static PreviewLayer Only(StreamService s, PreviewLayerKind kind) => Assert.Single(s.Layers.Layers, l => l.Kind == kind);

    private static CameraChoice Webcam(SourcesViewModel s) => s.Cameras.First(c => c.Item.Id == "sim-uvc-webcam");

    [Fact]
    public void ChosenMode_SurvivesLayoutSwitchesAndDeviceRefresh() => Run(rig =>
    {
        var (_, hub, service) = Demo();
        var vm = rig.Open(service: service);
        var w = new MainWindow(vm);
        var s = vm.SourcePanel;
        Layout(w);
        w.SourcesEditor.CameraBox.SelectedItem = Webcam(s);
        Layout(w);
        s.CameraMode = s.CameraModes.Single(m => m.ToString() == "720p · 30 fps");
        w.SourcesEditor.LayoutBox.SelectedIndex = 1;
        Layout(w);
        w.SourcesEditor.LayoutBox.SelectedIndex = 2;
        Layout(w);
        Assert.Equal("720p · 30 fps", s.CameraMode!.ToString());
        Refresh(hub);
        Layout(w);
        Assert.Equal("720p · 30 fps", s.CameraMode!.ToString());
        Assert.Equal("720p · 30 fps", Only(service, PreviewLayerKind.CameraStub).BoundModeLabel);
        s.ToggleAdjust.Execute(null);
        Layout(w);
        Refresh(hub);
        Layout(w);
        var modes = Descendants(w.SourcesEditor).OfType<System.Windows.Controls.ComboBox>()
            .Single(c => ReferenceEquals(c.ItemsSource, s.CameraModes));
        Assert.Same(s.Camera, w.SourcesEditor.CameraBox.SelectedItem);
        Assert.Same(s.CameraMode, modes.SelectedItem);
        w.Close();
    });

    [Fact]
    public void NoCamera_StaysChosenAcrossDeviceRefresh() => Run(rig =>
    {
        var (_, hub, service) = Demo();
        var vm = rig.Open(service: service);
        var w = new MainWindow(vm);
        Layout(w);
        w.SourcesEditor.LayoutBox.SelectedIndex = 2;
        Layout(w);
        w.SourcesEditor.CameraBox.SelectedIndex = 0;
        Layout(w);
        var camera = Only(service, PreviewLayerKind.CameraStub);
        Assert.False(camera.IsBoundToDevice);
        Refresh(hub);
        Layout(w);
        Assert.Equal(0, w.SourcesEditor.CameraBox.SelectedIndex);
        Assert.False(camera.IsBoundToDevice);
        Assert.True(service.Layouts.CameraExplicitlyUnbound);

        w.SourcesEditor.CameraBox.SelectedIndex = 1;
        Layout(w);
        Refresh(hub);
        Layout(w);
        Assert.Equal(1, w.SourcesEditor.CameraBox.SelectedIndex);
        w.Close();
    });

    [Fact]
    public void LayerNote_FollowsCaptureIssuesAndTheFirstFrame() => Run(rig =>
    {
        var (_, _, service) = Demo();
        var s = rig.Open(service: service).SourcePanel;
        s.Camera = Webcam(s);
        s.Add(SourceKind.YourCamera);
        var camera = Only(service, PreviewLayerKind.CameraStub);
        var refreshes = 0;
        s.Refreshed += () => refreshes++;
        Assert.Contains("plain color block", s.LayerNote);

        Rig.Wait(Task.Run(() => camera.SetCaptureIssue("Camera disconnected.")));
        Rig.Until(() => refreshes > 0);
        Assert.StartsWith("Camera disconnected.", s.LayerNote);

        camera.SetCaptureIssue(null);
        refreshes = 0;
        Rig.Wait(Task.Run(() => camera.SetSolidSource(8, 8, 11, 22, 33)));
        Rig.Until(() => refreshes > 0);
        Assert.StartsWith("Video is coming in.", s.LayerNote);
    });

    [Fact]
    public void UnboundPhone_StaysUnboundAfterChoosingAWebcam() => Run(rig =>
    {
        var (_, hub, service) = Demo();
        var s = rig.Open(service: service).SourcePanel;
        s.Add(SourceKind.YourPhone);
        var phone = Only(service, PreviewLayerKind.PhoneStub);
        Assert.True(phone.IsBoundToDevice);
        s.Camera = s.Cameras[0];
        Assert.False(phone.IsBoundToDevice);
        s.Camera = Webcam(s);
        Assert.False(phone.IsBoundToDevice);
        Refresh(hub);
        Assert.False(phone.IsBoundToDevice);
        Assert.Equal("Your phone", phone.DisplayName);
    });

    [Fact]
    public void UnpluggedPhone_UnbindsItsLayer() => Run(rig =>
    {
        var (devices, hub, service) = Demo();
        var s = rig.Open(service: service).SourcePanel;
        s.Add(SourceKind.YourPhone);
        var phone = Only(service, PreviewLayerKind.PhoneStub);
        Assert.True(phone.IsBoundToDevice);
        devices.Remove("sim-phone-pixel-uvc");
        Refresh(hub);
        Rig.Until(() => !phone.IsBoundToDevice);
        Assert.Equal("Your phone", phone.DisplayName);
    });

    [Fact]
    public void UseMyPhone_WithoutAPhoneLayer_ShowsPairingOnlyWhileOn() => Run(rig =>
    {
        var service = new StreamService(_ => throw new InvalidOperationException());
        var host = service.PhoneCamera = new PhoneCameraHost(service.PhoneCamera.Feed, service.Cameras,
            new LocalHttpsCertificate(AppDataPaths.DataDirectory), () => IPAddress.Loopback, port: 0);
        var s = rig.Open(service: service).SourcePanel;
        Assert.Equal("Use my phone", s.PhoneButtonLabel);
        Assert.Equal(string.Empty, s.PhoneStatus);

        s.UseMyPhone.Execute(null);
        Assert.True(host.IsRunning, s.PhoneError);
        Assert.Contains("https://127.0.0.1:", s.PhoneStatus);
        Assert.Contains(host.Pairing!.PairingCode, s.PhoneStatus);
        Assert.DoesNotContain(service.Layers.Layers, l => l.Kind == PreviewLayerKind.PhoneStub && l.HasLiveCapture);

        s.UseMyPhone.Execute(null);
        Assert.False(host.IsRunning);
        Assert.Equal("Use my phone", s.PhoneButtonLabel);
        Assert.Equal(string.Empty, s.PhoneStatus);
    });

    [Fact]
    public void Pickers_UsePlainNames() => Run(rig =>
    {
        var s = rig.Open().SourcePanel;
        Assert.Equal(NamedLayoutCatalog.Entries.Count, s.Layouts.Count);
        Assert.Contains(s.Layouts, l => l.DisplayName.Contains("Screen and camera", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(s.Layouts, l => l.DisplayName.Contains("collection", StringComparison.OrdinalIgnoreCase));
        var names = s.AddChoices.Select(c => c.Label).ToList();
        foreach (var name in new[] { "Your camera", "Your phone", "Capture card", "Virtual camera" })
            Assert.Contains(names, n => n.Contains(name, StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(names, n => n.Contains("Display Capture", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain("Your screen", names);
    });

    [Fact]
    public void SwitchingLayouts_PlacesTheCameraAndAsksForOne() => Run(rig =>
    {
        var s = rig.Open().SourcePanel;
        s.Layout = L(NamedLayoutKind.ScreenAndCamera);
        Assert.NotEmpty(s.Layers);
        Assert.Contains("Plug in a camera", s.LayoutNote);
        s.Layout = L(NamedLayoutKind.Camera);
        Assert.Contains("Plug in a camera", s.LayoutNote);
        var camera = Only(rig.Service, PreviewLayerKind.CameraStub);
        Assert.True(camera.Visible);
        Assert.True(camera.Width >= 0.9f);
        s.Layout = L(NamedLayoutKind.Screen);
        Assert.False(camera.Visible);
        Assert.False(s.HasLayoutNote);
    });

    [Fact]
    public void UnhiddenPhone_StaysVisibleOnTheNextLayout() => Run(rig =>
    {
        var s = rig.Open().SourcePanel;
        s.Add(SourceKind.YourPhone);
        var phone = Only(rig.Service, PreviewLayerKind.PhoneStub);
        s.Layout = L(NamedLayoutKind.ScreenAndCamera);
        s.Layout = L(NamedLayoutKind.Screen);
        Assert.False(phone.Visible);
        s.Selected = s.Layers.Single(l => ReferenceEquals(l.Layer, phone));
        s.IsLayerVisible = true;
        Assert.True(phone.Visible);
        Assert.Equal("Layout: Custom", rig.Service.Layouts.StatusLine);
        s.Layout = L(NamedLayoutKind.ScreenAndCamera);
        Assert.True(phone.Visible);
    });

    [Fact]
    public void LayoutSwitch_KeepsEverythingHiddenAndVertical() => Run(rig =>
    {
        var vm = rig.Open();
        var w = new MainWindow(vm);
        vm.IsVerticalPreview = true;
        vm.HideEverything.Execute(null);
        vm.SourcePanel.Layout = L(NamedLayoutKind.ScreenAndCamera);
        Layout(w);
        Assert.Equal(NamedLayoutKind.ScreenAndCamera, rig.Service.Layouts.Current);
        Assert.True(vm.IsHidden && vm.IsVerticalPreview && vm.SourcePanel.IsCovered);
        Assert.True(rig.Service.Preview.IsPrivacyCoverVisible);
        Assert.True(rig.Service.VerticalPreview.IsPrivacyCoverVisible);
        Assert.False(w.Preview.HasFrame);
        Assert.Equal("Everything is hidden", w.PreviewMessage.Text);
        w.Close();
    });

    [Fact]
    public void Hiding_CoversThePreviewAndKeepsTheSourceList() => Run(rig =>
    {
        var vm = rig.Open();
        var w = new MainWindow(vm);
        vm.SourcePanel.Add(SourceKind.Text);
        Layout(w);
        Assert.False(rig.Service.Preview.IsPrivacyCoverVisible);
        w.HideEverythingButton.Command.Execute(null);
        Assert.True(rig.Service.Preview.IsPrivacyCoverVisible);
        Assert.True(vm.SourcePanel.IsCovered);
        Layout(w);
        Assert.Single(w.SourcesEditor.LayerList.Items);
        Assert.Equal(Visibility.Visible, w.PreviewMessage.Visibility);
        w.Close();
    });

    [Fact]
    public void VerticalToggle_HidesStoredFramesOnBothSides() => Run(rig =>
    {
        var vm = rig.OpenReady();
        var w = new MainWindow(vm);
        Rig.Wait(vm.ToggleSessionAsync());
        rig.Service.Preview.Publish(new byte[16 * 9 * 4], 16, 9);
        rig.Service.VerticalPreview.Publish(new byte[9 * 16 * 4], 9, 16);
        Rig.Until(() => w.Preview.HasFrame);
        vm.HideEverything.Execute(null);
        foreach (var vertical in new[] { true, false, true })
        {
            vm.IsVerticalPreview = vertical;
            rig.Service.VerticalPreview.Publish(new byte[9 * 16 * 4], 9, 16);
            Rig.Pump();
            Assert.False(w.Preview.HasFrame);
            Assert.True(rig.Service.VerticalPreview.IsPrivacyCoverVisible);
            Assert.False(rig.Service.VerticalPreview.TryGetLatest(out _, out _, out _));
            Assert.Equal("Everything is hidden", vm.PreviewMessage);
        }
        w.Close();
    });

    [Fact]
    public void IdleVerticalPreview_DropsStaleFramesAndUsesNineBySixteen() => Run(rig =>
    {
        var vm = rig.Open();
        var w = new MainWindow(vm);
        Layout(w);
        Assert.False(w.VerticalToggle.IsChecked);
        Assert.Equal("What viewers see", vm.PreviewHeading);
        rig.Service.VerticalPreview.Publish(new byte[8 * 16 * 4], 8, 16);
        vm.IsVerticalPreview = true;
        Layout(w);
        Assert.False(rig.Service.VerticalPreview.TryGetLatest(out _, out _, out _));
        Assert.False(rig.Service.VerticalPreview.IsPrivacyCoverVisible);
        Assert.Equal("Vertical preview", vm.PreviewHeading);
        Assert.Equal(9.0 / 16.0, w.PreviewSurface.ActualWidth / w.PreviewSurface.ActualHeight, 1);
        Assert.Equal((1080, 1920), (rig.Service.Vertical.Width, rig.Service.Vertical.Height));
        vm.IsVerticalPreview = false;
        Layout(w);
        Assert.True(w.PreviewSurface.ActualWidth > w.PreviewSurface.ActualHeight);
        w.Close();
    });

    [Fact]
    public void MoveButtons_TurnOffAtTheEndsAndWhenEmpty() => Run(rig =>
    {
        var s = rig.Open().SourcePanel;
        void Expect(bool forward, bool back) => Assert.Equal((forward, back), (s.Forward.CanExecute(null), s.Backward.CanExecute(null)));
        Expect(false, false);
        for (var i = 0; i < 3; i++) s.Add(SourceKind.Text);
        s.Selected = s.Layers[2];
        Expect(true, false);
        s.Selected = s.Layers[1];
        Expect(true, true);
        s.Selected = s.Layers[0];
        Expect(false, true);
        for (var i = 0; i < 3; i++) s.Remove.Execute(null);
        Assert.Null(s.Selected);
        Expect(false, false);
    });

    [Fact]
    public void VerticalToggle_RoutesCropAndRemovalDropsPlacement() => Run(rig =>
    {
        var vm = rig.Open();
        var s = vm.SourcePanel;
        var vertical = rig.Service.Vertical;
        s.Add(SourceKind.Text);
        var layer = rig.Service.Layers.Selected!;
        s.Crop[0].Value = 15;
        Assert.Equal(0.15f, layer.CropLeft, 3);
        Assert.Equal(0f, vertical.CropLeft);

        vm.IsVerticalPreview = true;
        s.Crop[0].Value = 30;
        s.Crop[1].Value = 10;
        Assert.Equal(0.30f, vertical.CropLeft, 3);
        Assert.Equal(0.10f, vertical.CropTop, 3);
        Assert.Equal(0.15f, layer.CropLeft, 3);

        vm.IsVerticalPreview = false;
        s.Crop[0].Value = 40;
        Assert.Equal(0.40f, layer.CropLeft, 3);
        Assert.Equal(0.30f, vertical.CropLeft, 3);

        vertical.EnsurePlacement(layer);
        Assert.True(vertical.TryGetPlacement(layer.Id, out _));
        s.Remove.Execute(null);
        Assert.Empty(rig.Service.Layers.Layers);
        Assert.False(vertical.TryGetPlacement(layer.Id, out _));
    });
}
