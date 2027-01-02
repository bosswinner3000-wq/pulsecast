using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using PulseCast.App.Capture;
using PulseCast.App.Models;
using PulseCast.App.Services;
using PulseCast.Studio.ViewModels;
using Xunit;
using static PulseCast.Studio.Tests.Ported;

namespace PulseCast.Studio.Tests;

[Collection("WPF")]
public class UxSafetyTests
{
    private const string Srt = "srt://127.0.0.1:9000";
    private const string Passphrase = "dummy-passphrase";

    private static List<Button> Buttons(MainWindow w, string label) =>
        Descendants(w.Root).OfType<Button>().Where(b => Equals(b.Content, label) || AutomationProperties.GetName(b) == label).ToList();

    private static Button Find(MainWindow w, string label) => Assert.Single(Buttons(w, label));

    private static void Click(Button b)
    {
        Assert.True(b.Command.CanExecute(null));
        b.Command.Execute(null);
        Rig.Pump();
    }

    private static void Stopped(ShellViewModel vm)
    {
        Rig.Until(() => vm.IsEditing && vm.GoLive.CanExecute(null), () => vm.Status);
        Rig.Pump();
    }

    private sealed class Updates : IAppUpdateSource
    {
        public bool IsSupported => true;
        public string? PendingVersion => null;
        public Task<string?> DownloadNewerAsync(CancellationToken cancellationToken) => Task.FromResult<string?>(null);
        public void ApplyAfterExit(bool restart) { }
    }

    private sealed class Rollback : IUpdateRollbackSource
    {
        public bool RolledBack;
        public string? ReconcileRollback() => "0.6.0";
        public void RollbackAfterExit() => RolledBack = true;
        public void DiscardRollback() { }
        public void ValidateRollback() { }
        public bool RestorePending => false;
    }

    private static Rollback WithRollback(Rig rig)
    {
        var rollback = new Rollback();
        var updater = new QuietUpdater(new Updates(), rig.Dir, () => false, rollback);
        Assert.False(MaintenanceViewModel.BeginLaunch(updater, rig.Dir, false, false));
        rig.Advanced = new AdvancedHost { Updater = updater, LoadLicenses = () => null };
        return rollback;
    }

    private static void RequireEncryption() => ConfigurationService.Save(new StreamPreferences
    {
        FirstRunCompleted = true,
        Destination = OutputDestination.CustomSrt,
        ServerUrl = Srt + "?passphrase=" + Passphrase,
        AlsoSendTo = OutputDestination.CustomSrt,
        AlsoServerUrl = Srt + "?passphrase=" + Passphrase
    });

    // U1

    [Fact]
    public void HideButton_SaysItEndsTheStream_AndSitsApart() => Run(rig =>
    {
        var vm = rig.OpenReady();
        vm.IsReplayOn = true;
        var w = new MainWindow(vm);
        Layout(w);
        Assert.Equal("Hide everything", w.HideEverythingButton.Content);
        Assert.True(Bounds(w, w.HideEverythingButton).Left - Bounds(w, w.SaveReplayButton).Right >= 20);

        Rig.Wait(vm.ToggleSessionAsync());
        Rig.Pump();
        Assert.Equal("Hide and end stream", w.HideEverythingButton.Content);
        Layout(w);
        Assert.True(Bounds(w, w.Stage).Contains(Bounds(w, w.HideEverythingButton)));
        Click(w.HideEverythingButton);
        Stopped(vm);
        Assert.Equal(StreamStatus.Stopped, rig.Service.Status);
        Close(vm, w);
    });

    [Fact]
    public void ShowPreviewAgain_RestoresOnlyThePreview_AndHidingWorksAgain() => Run(rig =>
    {
        var vm = rig.Open(capture: true);
        vm.IsReplayOn = true;
        vm.StreamKey = Rig.Key;
        var w = new MainWindow(vm);
        Rig.Wait(vm.PickScreenAsync());
        Rig.Until(() => w.Preview.HasFrame, () => vm.Status);
        var before = rig.Service.PreviewSession;
        Layout(w);
        var show = Find(w, "Show preview again");
        Assert.Equal(Visibility.Collapsed, show.Visibility);

        vm.HideEverything.Execute(null);
        vm.Commands.Surface.SetPrivacyOff(false);
        Assert.True(vm.IsHidden);
        Layout(w);
        Assert.Equal(Visibility.Visible, show.Visibility);
        var help = Assert.IsType<string>(show.ToolTip);
        Assert.Contains("preview only", help);
        Assert.Contains("does not start streaming", help);
        Assert.Equal(help, AutomationProperties.GetHelpText(show));
        Assert.Equal(help, w.ShowPreviewNote.Text);
        Assert.Equal(Visibility.Collapsed, w.ShowPreviewNote.Visibility);
        var onFocus = Assert.IsType<DataTrigger>(Assert.Single(w.ShowPreviewNote.Style.Triggers));
        var focus = Assert.IsType<System.Windows.Data.Binding>(onFocus.Binding);
        Assert.Equal((show.Name, nameof(UIElement.IsKeyboardFocused)), (focus.ElementName, focus.Path.Path));

        Click(show);
        Rig.Until(() => !vm.IsHidden, () => vm.Status);
        Assert.False(vm.SourcePanel.IsCovered);
        Assert.DoesNotContain("hidden", vm.Status);
        Rig.Until(() => w.Preview.HasFrame, () => vm.Status);
        Assert.NotSame(before, rig.Service.PreviewSession);
        Assert.Empty(rig.Launches);

        vm.HideEverything.Execute(null);
        Assert.False(w.Preview.HasFrame);
        Assert.True(rig.Service.Preview.IsPrivacyCoverVisible);
        Click(show);
        Rig.Until(() => w.Preview.HasFrame, () => vm.Status);

        Rig.Wait(vm.ToggleSessionAsync());
        Assert.Equal(StreamStatus.Running, rig.Service.Status);
        rig.Service.Replay.AdmitSyntheticSeconds(2);
        vm.HideEverything.Execute(null);
        Stopped(vm);
        var launches = rig.Launches.Count;
        Click(show);
        Rig.Until(() => w.Preview.HasFrame, () => vm.Status);
        Assert.Equal(launches, rig.Launches.Count);
        Assert.Equal(StreamStatus.Stopped, rig.Service.Status);
        Assert.Equal(0, rig.Service.Replay.BufferedFrameCount);
        Assert.DoesNotContain("hidden", vm.Status);

        vm.Commands.Surface.SetPrivacyOff(true);
        Assert.True(vm.IsHidden);
        Assert.False(w.Preview.HasFrame);
        Close(vm, w);
    });

    [Fact]
    public void ShowPreviewAgain_WaitsForTheStop_AndDropsOldFrames() => Run(rig =>
    {
        var vm = rig.OpenReady();
        var w = new MainWindow(vm);
        Layout(w);
        var show = Find(w, "Show preview again");
        Rig.Wait(vm.ToggleSessionAsync());
        rig.Service.Preview.Publish(new byte[16 * 9 * 4], 16, 9);
        rig.Service.VerticalPreview.Publish(new byte[16 * 9 * 4], 16, 9);
        vm.HideEverything.Execute(null);
        Assert.False(show.Command.CanExecute(null));
        show.Command.Execute(null);
        Assert.True(vm.IsHidden);
        Stopped(vm);

        var help = Assert.IsType<string>(show.ToolTip);
        Assert.Contains("preview only", help);
        Assert.Contains("does not start streaming", help);
        Assert.Equal(help, AutomationProperties.GetHelpText(show));
        Assert.Equal(help, w.ShowPreviewNote.Text);
        Assert.Equal(Visibility.Collapsed, w.ShowPreviewNote.Visibility);
        var onFocus = Assert.IsType<DataTrigger>(Assert.Single(w.ShowPreviewNote.Style.Triggers));
        var focus = Assert.IsType<System.Windows.Data.Binding>(onFocus.Binding);
        Assert.Equal((show.Name, nameof(UIElement.IsKeyboardFocused)), (focus.ElementName, focus.Path.Path));

        Click(show);
        Rig.Until(() => !vm.IsHidden, () => vm.Status);
        Assert.False(w.Preview.HasFrame);
        Assert.False(rig.Service.Preview.TryGetLatest(out _, out _, out _));
        Assert.False(rig.Service.VerticalPreview.TryGetLatest(out _, out _, out _));
        Close(vm, w);
    });

    // U3

    [Fact]
    public void Stop_StaysReachable_WhenThePanelIsCollapsed() => Run(rig =>
    {
        var vm = rig.OpenReady();
        var w = new MainWindow(vm);
        vm.IsDestinationOpen = false;
        Rig.Wait(vm.ToggleSessionAsync());
        Layout(w);
        var stop = Buttons(w, "Stop streaming").Single(b => b != w.GoLiveButton);
        Assert.Equal(Visibility.Visible, stop.Visibility);
        Assert.True(stop.ActualWidth > 0);
        Assert.True(Bounds(w, w.Stage).Contains(Bounds(w, stop)));
        Click(stop);
        Stopped(vm);
        Assert.Equal(Visibility.Collapsed, stop.Visibility);
        Close(vm, w);
    });

    [Fact]
    public void DesktopStop_IgnoresAQuickSecondClick() => Run(rig =>
    {
        var vm = rig.OpenReady();
        var now = TimeSpan.Zero;
        vm.Clock = () => now;
        vm.StopGuard = TimeSpan.FromSeconds(1.5);
        var w = new MainWindow(vm);
        Layout(w);
        void Start()
        {
            Click(w.GoLiveButton);
            Assert.True(vm.IsRunning, vm.Status);
            Rig.Until(() => vm.Badge == "LIVE", () => vm.Status);
            Click(w.GoLiveButton);
            Assert.True(vm.IsRunning);
            Assert.True(vm.StopInFlight.IsCompleted);
        }

        Start();
        now += TimeSpan.FromSeconds(2);
        Click(w.GoLiveButton);
        Stopped(vm);

        Start();
        Rig.Wait(vm.ToggleSessionAsync());
        Stopped(vm);

        Start();
        Assert.True(vm.TryHotkey(HotkeyKey.F10, HotkeyKey.None));
        Stopped(vm);

        Start();
        Rig.Wait(vm.Commands.Surface.TryBeginCommand("stop")!);
        Stopped(vm);

        Start();
        Close(vm, w);
        Assert.Equal(StreamStatus.Stopped, rig.Service.Status);
    });

    [Fact]
    public void Closing_WhileLive_AsksFirst() => Run(rig =>
    {
        var vm = rig.OpenReady();
        vm.AskBeforeClosing = true;
        var w = new MainWindow(vm);
        Rig.Wait(vm.ToggleSessionAsync());
        w.Close();
        Layout(w);
        Assert.True(vm.Confirmation.IsOpen);
        Assert.False(vm.IsShellEnabled);
        Assert.Equal("Keep streaming", w.KeepButton.Content);
        Assert.True(Bounds(w, w.Root).Contains(Bounds(w, w.KeepButton)));
        Click(w.KeepButton);
        Assert.True(vm.IsRunning && vm.IsShellEnabled);

        w.Close();
        vm.CloseOverlay.Execute(null);
        Assert.False(vm.Confirmation.IsOpen);
        Assert.True(vm.IsRunning);

        w.Close();
        Rig.Wait(vm.ToggleSessionAsync());
        Stopped(vm);
        Assert.False(vm.Confirmation.IsOpen);

        Rig.Wait(vm.ToggleSessionAsync());
        w.Close();
        Click(w.ConfirmButton);
        Rig.Until(() => rig.Service.Status == StreamStatus.Stopped, () => vm.Status);
    });

    [Fact]
    public void Closing_ForWindowsShutdownOrACrash_DoesNotAsk() => Run(rig =>
    {
        var vm = rig.OpenReady();
        vm.AskBeforeClosing = true;
        var w = new MainWindow(vm);
        Rig.Wait(vm.ToggleSessionAsync());
        vm.Maintenance.SkipUpdate();
        w.Close();
        Assert.False(vm.Confirmation.IsOpen);
        Rig.Until(() => rig.Service.Status == StreamStatus.Stopped, () => vm.Status);
    });

    [Fact]
    public void UndoRemove_KeepsCameraChoices() => Run(rig =>
    {
        var service = WithCameras(new PulseCast.App.Capture.Camera.CameraDeviceHub(
            PulseCast.App.Capture.Camera.SimulatedCameraDeviceEnumerator.CreateDemo(),
            new PulseCast.App.Capture.Camera.SimulatedCameraHotPlugWatcher()));
        var vm = rig.Open(service: service);
        var s = vm.SourcePanel;
        s.Layout = NamedLayoutCatalog.Get(NamedLayoutKind.ScreenAndCamera);
        var camera = Assert.Single(service.Layers.Layers);
        var device = camera.BoundDeviceId;
        Assert.NotNull(device);
        camera.SetSourceBgra(new byte[16], 2, 2);
        s.IsLayerVisible = false;

        s.Remove.Execute(null);
        s.UndoRemove.Execute(null);
        Assert.Same(camera, Assert.Single(service.Layers.Layers));
        Assert.False(camera.Visible);
        Assert.Equal(device, camera.BoundDeviceId);
        Assert.False(camera.HasLiveCapture);

        s.Remove.Execute(null);
        s.Layout = NamedLayoutCatalog.Get(NamedLayoutKind.Screen);
        Assert.False(s.CanUndoRemove);

        s.Layout = NamedLayoutCatalog.Get(NamedLayoutKind.ScreenAndCamera);
        service.Layers.Select(service.Layers.Layers[0].Id);
        s.Remove.Execute(null);
        Assert.True(s.CanUndoRemove);
        s.Camera = s.Cameras.First(c => c.Item.Id is null);
        Assert.False(s.CanUndoRemove);
        s.UndoRemove.Execute(null);
        Assert.DoesNotContain(service.Layers.Layers, l => l.IsBoundToDevice);

        s.Add(SourceKind.Text);
        s.Remove.Execute(null);
        vm.HideEverything.Execute(null);
        Assert.False(s.CanUndoRemove);
    });

    // U4

    [Fact]
    public void Rollback_AsksFirst() => Run(rig =>
    {
        var rollback = WithRollback(rig);
        var vm = rig.Open();
        var closed = false;
        vm.Maintenance.CloseRequested += () => closed = true;
        var w = new MainWindow(vm);
        Layout(w);
        var button = MainWindow.Part<Button>(w.UpdateHost, "RollBackButton")!;
        Click(button);
        Assert.False(closed);
        Assert.Equal("Restore previous version", button.Content);
        Layout(w);
        Assert.Contains(Descendants(w.Root).OfType<TextBlock>(), t => t.Text.Contains("will be lost"));
        Click(Find(w, "Keep this version"));
        Assert.False(closed);
        Click(button);
        Click(Find(w, "Restore and restart"));
        Assert.True(closed);
        Rig.Wait(vm.ShutdownAsync());
        Assert.True(vm.Maintenance.Finish());
        Assert.True(rollback.RolledBack);
    });

    [Fact]
    public void RemovingASource_ClearsSelection_AndCanBeUndone() => Run(rig =>
    {
        var vm = rig.Open();
        var s = vm.SourcePanel;
        var graph = rig.Service.Layers;
        var w = new MainWindow(vm);
        s.Add(SourceKind.Text);
        s.LayerText = "Hello";
        var first = graph.Selected!;
        graph.SetGeometry(first.Id, 0.1f, 0.2f, 0.3f, 0.4f);
        graph.SetCrop(first.Id, 0.1f, 0, 0, 0);
        var placement = rig.Service.Vertical.EnsurePlacement(first);
        placement.X = 0.05f;
        s.Add(SourceKind.Text);
        var second = graph.Selected!;
        graph.Select(first.Id);

        s.Remove.Execute(null);
        Assert.Null(s.Selected);
        s.Remove.Execute(null);
        Assert.Same(second, Assert.Single(graph.Layers));

        Layout(w);
        Click(w.SourcesEditor.UndoRemoveButton);
        Assert.Equal([first, second], graph.Layers);
        Assert.Same(first, graph.Selected);
        Assert.Equal("Hello", s.LayerText);
        Assert.Equal(0.2f, first.Y, 3);
        Assert.Equal(0.1f, first.CropLeft, 3);
        Assert.True(rig.Service.Vertical.TryGetPlacement(first.Id, out var restored));
        Assert.Equal(0.05f, restored.X, 3);
        Close(vm, w);
    });

    // U5

    [Fact]
    public void Passphrase_HasItsOwnMaskedBox_AndIsNeverSaved() => Run(rig =>
    {
        RequireEncryption();
        var vm = rig.Open();
        vm.Input = ShellViewModel.TestInput;
        vm.StreamKey = Rig.Key;
        vm.AlsoStreamKey = Rig.Key;
        var w = new MainWindow(vm);
        Layout(w);
        var boxes = Descendants(w.Root).OfType<PasswordBox>().ToList();
        var box = Assert.Single(boxes, b => AutomationProperties.GetName(b) == "Passphrase");
        var also = w.AlsoPassphraseBox;
        Assert.Equal("Second passphrase", AutomationProperties.GetName(also));
        Assert.DoesNotContain("?passphrase=", vm.Status);

        box.Password = Passphrase;
        also.Password = Passphrase + " &2";
        Rig.Pump();
        Assert.Equal(Srt, w.ServerUrlBox.Text);
        Assert.False(vm.NeedsSrtPassphrase || vm.AlsoNeedsSrtPassphrase);
        Assert.True(vm.GoLive.CanExecute(null), vm.Status);

        Rig.Wait(vm.ToggleSessionAsync());
        Assert.True(vm.IsRunning, vm.Status);
        Assert.Contains(rig.Launches.SelectMany(a => a), a => a.Contains("passphrase=" + Passphrase));
        Assert.DoesNotContain(Passphrase, vm.Status);
        Rig.Wait(vm.ToggleSessionAsync());
        Stopped(vm);
        vm.OpenSettings.Execute(null);
        vm.CloseSettings.Execute(null);
        Assert.DoesNotContain(Passphrase, System.IO.File.ReadAllText(ConfigurationService.ConfigFilePath));
        Assert.True(ConfigurationService.Load().SrtEncryptionRequired);

        // The passphrase belongs to one server.
        vm.ServerUrl = "srt://127.0.0.2:9000";
        Rig.Pump();
        Assert.Equal(string.Empty, box.Password);
        vm.ServerUrl = Srt;
        vm.StreamKey = Rig.Key;
        // The second destination still encrypts to this server, so the requirement can't be dropped.
        Assert.Contains(ShellViewModel.SrtSharedText, vm.Status);
        vm.AlsoSrtPassphrase = string.Empty;
        Assert.True(vm.NeedsSrtPassphrase);
        Close(vm, w);
    });

    [Fact]
    public void StoppingEncryption_CanBeUndone() => Run(rig =>
    {
        RequireEncryption();
        var vm = rig.Open();
        vm.StreamKey = Rig.Key;
        var w = new MainWindow(vm);
        Layout(w);
        Assert.Equal("Stop requiring encryption", AutomationProperties.GetName(w.SendWithoutEncryptionButton));
        Click(w.SendWithoutEncryptionButton);
        Assert.False(ConfigurationService.Load().SrtEncryptionRequired);
        Layout(w);
        Click(Buttons(w, "Undo").Single(b => AutomationProperties.GetName(b) == "Undo and require encryption again"));
        Assert.True(vm.NeedsSrtPassphrase);
        Assert.True(ConfigurationService.Load().SrtEncryptionRequired);
        vm.ServerUrl = Srt + "?passphrase=" + Passphrase;
        Assert.Contains("Second destination: ", vm.Status);
        Assert.Contains("Settings", vm.Status);
        Close(vm, w);
    });

    [Fact]
    public void SecondDestinationPassphrase_IsLinkedFromTheMainPanel() => Run(rig =>
    {
        RequireEncryption();
        var vm = rig.Open();
        vm.ServerUrl = Srt + "?passphrase=" + Passphrase;
        var w = new MainWindow(vm);
        Layout(w);
        Click(Find(w, "Enter second passphrase"));
        Assert.True(vm.IsSettingsOpen && vm.IsAdvancedOpen);
        Close(vm, w);
    });
}
