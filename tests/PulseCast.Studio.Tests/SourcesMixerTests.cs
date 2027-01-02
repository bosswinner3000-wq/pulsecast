using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using PulseCast.App.Capture;
using PulseCast.App.Capture.Camera;
using PulseCast.App.Models;
using PulseCast.App.Services;
using PulseCast.Studio.Controls;
using Xunit;

namespace PulseCast.Studio.Tests;

[Collection("WPF")]
public class SourcesMixerTests
{
    private static void Run(Action<Rig> test) => Sta.Run(() =>
    {
        using var rig = new Rig();
        test(rig);
    });

    private static StreamService WithCameras(CameraDeviceHub? hub = null) =>
        new(_ => throw new InvalidOperationException(), hub ?? CameraDeviceServices.CreateSimulatedDemoHub());

    private static void SaveKeys()
    {
        ConfigurationService.Save(new StreamPreferences { SaveKeyForReuse = true, SaveAlsoKeyForReuse = true });
        Assert.True(StreamKeyStore.TrySave(StreamKeySlot.Primary, Rig.Key, out _));
        Assert.True(StreamKeyStore.TrySave(StreamKeySlot.Also, "second-dummy-key", out _));
    }

    private static void AssertKeysKept(Rig rig)
    {
        Assert.Equal(Rig.Key, StreamKeyStore.TryLoad(StreamKeySlot.Primary).Key);
        Assert.Equal("second-dummy-key", StreamKeyStore.TryLoad(StreamKeySlot.Also).Key);
        var again = rig.Open();
        Assert.True(again.RememberKey && again.RememberAlsoKey);
        Assert.Equal(Rig.Key, again.StreamKey);
        Assert.Equal("second-dummy-key", again.AlsoStreamKey);
    }

    [Fact]
    public void Guide_OpensOnFirstRunAndAppliesChoices() => Run(rig =>
    {
        var vm = rig.Open(app: true);
        Assert.True(vm.Guide.IsOpen);
        Assert.False(vm.IsShellEnabled);
        Assert.Equal(OutputDestination.Twitch, vm.Guide.Destination);

        vm.Guide.Destination = OutputDestination.YouTube;
        vm.Guide.Next.Execute(null);
        Assert.True(vm.Guide.IsSourceStep);
        vm.Guide.Layout = NamedLayoutCatalog.Get(NamedLayoutKind.ScreenAndCamera);
        Rig.Wait(vm.PickScreenAsync());
        vm.Guide.Next.Execute(null);
        Assert.Contains("YouTube", vm.Guide.DoneText);
        Assert.Equal(OutputDestination.LocalTest, vm.Destination);
        vm.Guide.Next.Execute(null);

        Assert.False(vm.Guide.IsOpen);
        Assert.True(vm.IsShellEnabled);
        Assert.Equal(OutputDestination.YouTube, vm.Destination);
        Assert.Equal(NamedLayoutKind.ScreenAndCamera, rig.Service.Layouts.Current);
        var saved = ConfigurationService.Load();
        Assert.True(saved.FirstRunCompleted);
        Assert.Equal(OutputDestination.YouTube, saved.Destination);
        Assert.False(saved.SaveKeyForReuse);
        Assert.False(rig.Open(app: true).Guide.IsOpen);
    });

    [Fact]
    public void Guide_SkipChangesNothingAndStaysClosed() => Run(rig =>
    {
        var vm = rig.Open(app: true);
        vm.Guide.Skip.Execute(null);
        Assert.Equal(OutputDestination.LocalTest, vm.Destination);
        Assert.True(ConfigurationService.Load().FirstRunCompleted);
        Assert.False(rig.Open(app: true).Guide.IsOpen);

        vm.OpenSetupGuide.Execute(null);
        Assert.True(vm.Guide.IsOpen);
        Assert.Equal(OutputDestination.LocalTest, vm.Guide.Destination);
    });

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void Guide_KeepsSavedKeysAcrossLaunches(bool finish, bool unreadable) => Run(rig =>
    {
        SaveKeys();
        if (unreadable) File.WriteAllText(ConfigurationService.ConfigFilePath, "{ broken");
        var vm = rig.Open(app: true);
        var w = new MainWindow(vm);
        Assert.True(vm.Guide.IsOpen);
        if (finish) for (var i = 0; i < 3; i++) vm.Guide.Next.Execute(null);
        else vm.Guide.Skip.Execute(null);
        Rig.Pump();

        Assert.True(vm.IsShellEnabled);
        if (unreadable)
        {
            Assert.Equal("{ broken", File.ReadAllText(ConfigurationService.ConfigFilePath));
            Assert.Contains("Could not read preferences", vm.Status);
        }
        else
        {
            Assert.DoesNotContain(Rig.Key, File.ReadAllText(ConfigurationService.ConfigFilePath));
        }

        AssertKeysKept(rig);
        w.Close();
    });

    [Fact]
    public void Guide_KeepsAKeyThatCouldNotBeReadYet() => Run(rig =>
    {
        SaveKeys();
        using (new FileStream(StreamKeyStore.FilePath(StreamKeySlot.Primary), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var vm = rig.Open(app: true);
            Assert.Equal(string.Empty, vm.StreamKey);
            var w = new MainWindow(vm);
            for (var i = 0; i < 3; i++) vm.Guide.Next.Execute(null);
            Rig.Pump();
            w.Close();
        }

        AssertKeysKept(rig);
    });

    [Fact]
    public void Guide_IsOffWhileLive() => Run(rig =>
    {
        var vm = rig.OpenReady();
        Rig.Wait(vm.ToggleSessionAsync());
        Assert.False(vm.OpenSetupGuide.CanExecute(null));
    });

    [Fact]
    public void Layers_AddReorderEditAndRemove() => Run(rig =>
    {
        var s = rig.Open().SourcePanel;
        var graph = rig.Service.Layers;
        Assert.True(s.IsEmpty);
        Assert.False(s.Remove.CanExecute(null));

        s.Add(SourceKind.Text);
        var back = graph.Selected!;
        s.Add(SourceKind.CaptureCard);
        var front = graph.Selected!;
        Assert.Same(front, s.Layers[0].Layer);
        Assert.False(s.Forward.CanExecute(null));
        Assert.True(s.HasLayerNote);

        s.Backward.Execute(null);
        Assert.Same(front, graph.Layers[0]);
        Assert.Same(front, s.Selected!.Layer);
        s.Forward.Execute(null);
        Assert.Same(front, graph.Layers[1]);
        s.Remove.Execute(null);
        Assert.Null(s.Selected);
        graph.Select(back.Id);

        s.LayerText = "Hello ";
        Assert.Equal("Hello ", s.LayerText);
        s.LayerText = "Hello there";
        Assert.Equal("Hello there", back.TextContent);
        s.Opacity = 50;
        Assert.Equal(0.5f, back.Opacity, 2);
        s.Placement[0].Value = 20;
        Assert.Equal(0.2f, back.X, 2);
        s.Crop[1].Value = 10;
        Assert.Equal(0.1f, back.CropTop, 2);
        s.IsLayerVisible = false;
        Assert.False(back.Visible);
        Assert.Contains("hidden", s.Selected!.ToString());
    });

    [Fact]
    public void VerticalEdits_LeaveTheMainLayoutAlone() => Run(rig =>
    {
        var vm = rig.Open();
        var s = vm.SourcePanel;
        s.Add(SourceKind.Text);
        var layer = rig.Service.Layers.Selected!;
        var x = layer.X;
        Assert.False(s.EditVertical);

        vm.AlsoSendTo = OutputDestination.YouTube;
        Assert.True(s.EditVertical);
        s.Placement[0].Value = 15;
        s.Crop[0].Value = 10;
        Assert.Equal(0.15f, rig.Service.Vertical.EnsurePlacement(layer).X, 2);
        Assert.Equal(0.1f, rig.Service.Vertical.CropLeft, 2);
        Assert.Equal(x, layer.X);
        Assert.Equal(0f, layer.CropLeft);

        vm.AlsoSendTo = DualOutput.Off;
        Assert.False(s.EditVertical);
    });

    [Fact]
    public void Cameras_BindAndFollowPlugging() => Run(rig =>
    {
        var devices = SimulatedCameraDeviceEnumerator.CreateDemo();
        var hub = new CameraDeviceHub(devices, new SimulatedCameraHotPlugWatcher());
        var s = rig.Open(service: WithCameras(hub)).SourcePanel;
        s.Layout = NamedLayoutCatalog.Get(NamedLayoutKind.ScreenAndCamera);
        s.Camera = s.Cameras.First(c => c.Item.Id == "sim-uvc-webcam");
        var layer = rig.Service.Layers.Layers.Single(l => l.Kind == PreviewLayerKind.CameraStub);
        Assert.Equal("sim-uvc-webcam", layer.BoundDeviceId);
        Assert.True(s.HasCameraModes);

        var other = s.CameraModes.First(m => m != s.CameraMode);
        s.CameraMode = other;
        Assert.Equal(other.Item.Mode!.IdentityKey, layer.BoundModeKey);

        s.Add(SourceKind.YourPhone);
        s.UseMyPhone.Execute(null);
        Assert.True(rig.Service.Layers.Selected!.IsBoundToDevice);

        var count = s.Cameras.Count;
        var webcam = hub.FindById("sim-uvc-webcam")!;
        s.Camera = s.Cameras.First(c => c.Item.Id == webcam.Id);
        devices.Remove(webcam.Id);
        Rig.Wait(Task.Run(hub.Refresh));
        Rig.Until(() => s.Cameras.Count == count - 1);
        Assert.Null(s.Camera!.Item.Id);
        devices.Add(webcam);
        Rig.Wait(Task.Run(hub.Refresh));
        Rig.Until(() => s.Camera!.Item.Id == webcam.Id);

        s.Camera = s.Cameras[0];
        devices.Remove(webcam.Id);
        Rig.Wait(Task.Run(hub.Refresh));
        Rig.Until(() => s.Cameras.Count == count - 1);
        Assert.Null(s.Camera!.Item.Id);
    });

    [Fact]
    public void BrowserPhone_ShowsPairingUntilStopped() => Run(rig =>
    {
        var service = new StreamService(_ => throw new InvalidOperationException());
        service.PhoneCamera = new PulseCast.App.Capture.Phone.PhoneCameraHost(service.PhoneCamera.Feed, service.Cameras,
            new PulseCast.App.Capture.Phone.LocalHttpsCertificate(AppDataPaths.DataDirectory), () => System.Net.IPAddress.Loopback, port: 0);
        var vm = rig.Open(service: service);
        var w = new MainWindow(vm);
        var s = vm.SourcePanel;
        s.Add(SourceKind.YourPhone);
        s.UseMyPhone.Execute(null);
        Layout(w);
        Assert.True(s.IsPhoneRunning);
        Assert.NotNull(w.SourcesEditor.PhoneQrImage.Source);
        Assert.Equal(PulseCast.App.Capture.Phone.PhoneCameraHost.StopLabel, s.PhoneButtonLabel);
        Assert.DoesNotContain(service.PhoneCamera.Pairing!.PairingCode, vm.Status);

        vm.Sound.Refresh();
        Layout(w);
        AssertAccessible(w);
        var phone = vm.Sound.Channels[2];
        Assert.Equal("Phone microphone", phone.Name);
        phone.Volume = 50;
        phone.IsMuted = true;
        Assert.Equal(0.5f, service.Mixer.Phone.Level, 2);
        Assert.True(service.Mixer.Phone.IsMuted);
        Assert.False(service.Mixer.Microphone.IsMuted);
        var sliders = Descendants(w.MixerEditor).OfType<Slider>().ToList();
        Assert.Equal(3, sliders.Count);
        foreach (var control in Descendants(w.MixerEditor).OfType<Control>().Where(c => c is Slider or ToggleButton))
        {
            var bounds = control.TransformToAncestor(w.MixerEditor).TransformBounds(new Rect(control.RenderSize));
            Assert.True(bounds.Width >= 40 && bounds.Right <= w.MixerEditor.ActualWidth + 1, $"{control.GetType().Name} at {bounds}");
        }

        s.Remove.Execute(null);
        Assert.True(s.IsPhoneRunning);
        s.UseMyPhone.Execute(null);
        Assert.False(s.IsPhoneRunning);
        vm.Sound.Refresh();
        Assert.Equal(2, vm.Sound.Channels.Count);
        Assert.Null(s.PhoneQr);

        s.UseMyPhone.Execute(null);
        Rig.Wait(vm.ShutdownAsync());
        Assert.False(service.PhoneCamera.IsRunning);
        w.Close();
    });

    [Fact]
    public void Guide_CanPickAScreenFromTheTestPattern() => Run(rig =>
    {
        var vm = rig.Open();
        vm.Input = PulseCast.Studio.ViewModels.ShellViewModel.TestInput;
        vm.OpenSetupGuide.Execute(null);
        Assert.True(vm.Guide.PickScreen.CanExecute(null));
        vm.Guide.PickScreen.Execute(null);
        Assert.Equal("Fake display", vm.SourceLabel);
        Assert.True(vm.Guide.PickScreen.CanExecute(null));
    });

    [Fact]
    public void StudioMode_StagesTheLayout() => Run(rig =>
    {
        var vm = rig.Open();
        vm.CameraLayout.ApplyStudioMode(true, null, vm.SourcePanel.Layout);
        var camera = NamedLayoutCatalog.Get(NamedLayoutKind.Camera);
        vm.SourcePanel.Layout = camera;
        Assert.Equal(NamedLayoutKind.Screen, rig.Service.Layouts.Current);
        Assert.Same(camera, vm.SourcePanel.Layout);
        Assert.EndsWith(camera.DisplayName, rig.Service.Studio.PreviewLook);
    });

    [Fact]
    public void SavedLayouts_ComeBackWithoutKeys() => Run(rig =>
    {
        ConfigurationService.Save(new StreamPreferences { FirstRunCompleted = true });
        var vm = rig.Open(app: true, service: WithCameras());
        vm.SourcePanel.Layout = NamedLayoutCatalog.Get(NamedLayoutKind.ScreenAndCamera);
        vm.SourcePanel.Camera = vm.SourcePanel.Cameras.First(c => c.Item.Id == "sim-uvc-webcam");
        vm.SourcePanel.Add(SourceKind.Text);
        vm.SourcePanel.LayerText = "Welcome in";
        vm.SourcePanel.Add(SourceKind.Text);
        vm.SourcePanel.LayerText = "oops " + Rig.Key;
        vm.StreamKey = Rig.Key;
        Rig.Wait(vm.ShutdownAsync());

        Assert.DoesNotContain(Rig.Key, File.ReadAllText(SavedLayouts.DefaultPath));
        var again = rig.Open(app: true, service: WithCameras());
        Assert.Equal(NamedLayoutKind.ScreenAndCamera, again.SourcePanel.Layout.Kind);
        Assert.Equal("sim-uvc-webcam", again.SourcePanel.Camera!.Item.Id);
        Assert.Contains(rig.Service.Layers.Layers, l => l.TextContent == "Welcome in");
        Rig.Wait(again.ShutdownAsync());

        Assert.Contains(SavedLayouts.MissingCameraNotice, rig.Open(app: true).Status);
    });

    [Fact]
    public void Mixer_DrivesTheEngineAndFollowsIt() => Run(rig =>
    {
        var vm = rig.Open();
        var mic = vm.Sound.Channels[0];
        var channel = rig.Service.Mixer.Microphone;
        mic.Volume = 40;
        Assert.Equal(0.4f, channel.Level, 2);
        mic.IsMuted = true;
        Assert.True(channel.IsMuted);
        Assert.Equal("Muted", mic.MuteLabel);
        mic.ReduceNoise = mic.ClearerVoice = mic.EvenOutVolume = true;
        Assert.True(channel.NoiseReductionEnabled && channel.EqEnabled && channel.CompressorEnabled);

        mic.DelayText = "900";
        Assert.Equal(AudioMixerChannel.MaxManualSyncOffsetMs, channel.ManualSyncOffsetMs);
        Assert.Contains("250", mic.DelayNote);
        mic.DelayText = "30";
        Assert.Equal(30, channel.ManualSyncOffsetMs);
        Assert.Equal(string.Empty, mic.DelayNote);

        channel.IsMuted = false;
        Assert.False(mic.HasSyncStatus);
        channel.SetMeasuredSkewMs(0);
        vm.Sound.Refresh();
        Assert.False(mic.IsMuted);
        Assert.Equal("Sync: In sync", mic.SyncStatus);
        Assert.True(mic.HasSyncStatus);

        var pcm = new byte[1920];
        for (var i = 0; i < pcm.Length; i += 2) BitConverter.TryWriteBytes(pcm.AsSpan(i), (short)16000);
        Rig.Until(() =>
        {
            rig.Service.Mixer.ProcessChannel(AudioMixerChannelId.Desktop, pcm);
            vm.Sound.Refresh();
            return vm.Sound.Channels[1].Meter > 0;
        });
        rig.Service.Mixer.ResetMeters();
        vm.Sound.Refresh();
        Assert.Equal(0, vm.Sound.Channels[1].Meter);
    });

    private sealed class FakeOutputs : IMonitorOutputBackend
    {
        public List<AudioEndpointInfo> Devices { get; } =
            [new("speakers", "Speakers", AudioEndpointRole.Loopback, true), new("phones", "Headphones", AudioEndpointRole.Loopback, false)];
        public IReadOnlyList<AudioEndpointInfo> ListOutputs() => Devices;
        public IMonitorOutput? Open(string deviceId) => null;
    }

    [Fact]
    public void Monitoring_DrivesTheEngineAndKeepsAMissingDevice() => Run(rig =>
    {
        var vm = rig.Open();
        var monitor = rig.Service.Mixer.Monitor;
        var outputs = new FakeOutputs();
        monitor.Backend = outputs;
        var w = new MainWindow(vm);
        var sound = vm.Sound;
        sound.ToggleFilters.Execute(null);
        Assert.False(sound.IsMonitoring);

        sound.Channels[0].IsMonitored = true;
        Layout(w);
        AssertAccessible(w);
        Assert.True(rig.Service.Mixer.Microphone.MonitoringEnabled);
        Assert.True(sound.IsMonitoring);
        Assert.Equal(HeadphoneMonitor.WaitingStatus, sound.MonitorStatus);
        Assert.Equal(3, w.MixerEditor.MonitorDeviceBox.Items.Count);
        Assert.Equal(sound.MonitorDevices[0], w.MixerEditor.MonitorDeviceBox.SelectedItem);

        w.MixerEditor.MonitorDeviceBox.SelectedIndex = 2;
        Assert.Equal("phones", monitor.DeviceId);
        outputs.Devices.RemoveAt(1);
        sound.LoadMonitorDevices();
        Layout(w);
        Assert.Equal("phones", monitor.DeviceId);
        Assert.Equal("phones", ((MonitorDeviceChoice)w.MixerEditor.MonitorDeviceBox.SelectedItem).Id);

        monitor.SetSessionStatus(HeadphoneMonitor.NeedsSecondDeviceStatus);
        sound.Refresh();
        Assert.Equal(HeadphoneMonitor.NeedsSecondDeviceStatus, sound.MonitorStatus);
        sound.Channels[0].IsMonitored = false;
        Assert.False(sound.IsMonitoring);
        w.Close();
    });

    [Fact]
    public void Window_ShowsNamedControlsAndDragsLayers() => Run(rig =>
    {
        var vm = rig.Open(app: true, service: WithCameras());
        var w = new MainWindow(vm);
        Layout(w);
        Assert.Equal(Visibility.Visible, w.GuideView.Overlay.Visibility);
        Assert.False(w.Shell.IsEnabled);
        Assert.IsType<BrandLogo>(w.GuideView.GuideLogo);
        for (var i = 0; i < 3; i++)
        {
            Layout(w);
            AssertAccessible(w);
            var card = w.GuideView.Card.TransformToAncestor(w.Root).TransformBounds(new Rect(w.GuideView.Card.RenderSize));
            Assert.True(new Rect(0, 0, 864, 600).Contains(card));
            vm.Guide.Next.Execute(null);
        }

        vm.SourcePanel.Layout = NamedLayoutCatalog.Get(NamedLayoutKind.ScreenAndCamera);
        vm.SourcePanel.Add(SourceKind.Text);
        vm.SourcePanel.ToggleAdd.Execute(null);
        vm.SourcePanel.ToggleAdjust.Execute(null);
        vm.Sound.ToggleFilters.Execute(null);
        Layout(w);
        AssertAccessible(w);
        Assert.Equal(vm.SourcePanel.Layout, w.SourcesEditor.LayoutBox.SelectedItem);
        Assert.Same(vm.SourcePanel.Camera, w.SourcesEditor.CameraBox.SelectedItem);
        Assert.Same(vm.SourcePanel.Selected, w.SourcesEditor.LayerList.SelectedItem);

        w.SourcesEditor.CameraBox.SelectedIndex = 0;
        Layout(w);
        Assert.True(rig.Service.Layouts.CameraExplicitlyUnbound);

        var layer = rig.Service.Layers.Selected!;
        var o = w.LayerHandles;
        var start = new Point((layer.X + layer.Width / 2) * o.ActualWidth, (layer.Y + layer.Height / 2) * o.ActualHeight);
        var x = layer.X;
        Assert.True(o.BeginDrag(start));
        o.DragTo(new Point(start.X - o.ActualWidth / 10, start.Y));
        o.EndDrag();
        Assert.Equal(x - 0.1f, layer.X, 2);

        vm.SourcePanel.IsLayerVisible = false;
        Layout(w);
        Assert.Contains(Descendants(w.SourcesEditor.LayerList).OfType<TextBlock>(), t => t.Text.EndsWith("(hidden)"));
        vm.SourcePanel.IsLayerVisible = true;

        vm.HideEverything.Execute(null);
        Assert.False(o.BeginDrag(new Point(start.X - o.ActualWidth / 10, start.Y)));
        w.Close();
    });

    private static void AssertAccessible(MainWindow w)
    {
        foreach (var c in Descendants(w.Root).OfType<Control>().Where(c => c is ButtonBase or ComboBox or TextBox or Slider or ProgressBar or ListBox))
        {
            if (c.TemplatedParent is not (null or ContentPresenter)) continue;
            Assert.False(string.IsNullOrWhiteSpace(UIElementAutomationPeer.CreatePeerForElement(c).GetName()), $"{c.GetType().Name} has no name");
            if (c is not ProgressBar) Assert.NotNull(c.FocusVisualStyle);
        }
    }

    private static void Layout(Window w)
    {
        var root = (FrameworkElement)w.Content;
        var size = new Size(864, 600);
        for (var i = 0; i < 2; i++)
        {
            Rig.Pump();
            root.Measure(size);
            root.Arrange(new Rect(size));
            root.UpdateLayout();
        }
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            yield return child;
            foreach (var d in Descendants(child)) yield return d;
        }
    }
}
