using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PulseCast.App.Capture;
using PulseCast.App.Capture.Phone;
using PulseCast.App.Models;
using PulseCast.App.Services;
using PulseCast.App.Tests;
using PulseCast.Studio.Controls;
using PulseCast.Studio.ViewModels;
using Xunit;

namespace PulseCast.Studio.Tests;

[Collection("WPF")]
public class AdvancedTests
{
    private static void Run(Action<Rig> test) => Sta.Run(() =>
    {
        using var rig = new Rig();
        test(rig);
    });

    private static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static AdvancedHost RemoteRig(int port, Func<string, bool>? copy = null) =>
        new() { RemoteBindAddress = "127.0.0.1", RemotePort = port, Copy = copy ?? (_ => true), LoadLicenses = () => null };

    private static LocalLanResponse Send(ShellViewModel vm, string body)
    {
        var host = vm.Remote.Host;
        var request = new LocalLanRequest("POST", "/api/remote/command", "code=" + host.Pairing!.PairingCode, body, "127.0.0.1");
        var task = Task.Run(() => host.Router!.Handle(request));
        Rig.Wait(task);
        return task.Result;
    }

    [Fact]
    public void Remote_PairsAndDrivesTheSession() => Run(rig =>
    {
        var port = FreePort();
        string? copied = null;
        rig.Advanced = RemoteRig(port, t => { copied = t; return true; });
        var vm = rig.OpenReady();
        Assert.False(vm.Remote.IsOn);
        vm.OpenRemote.Execute(null);
        Assert.False(vm.IsShellEnabled);

        vm.Remote.Toggle.Execute(null);
        Assert.True(vm.Remote.IsOn);
        Assert.Equal("Remote on", vm.Remote.HeaderLabel);
        Assert.DoesNotContain(vm.Remote.Code, vm.Status);
        vm.Remote.CopyAddress.Execute(null);
        Assert.Equal(vm.Remote.Address, copied);

        using var http = new HttpClient();
        var page = http.GetStringAsync($"http://127.0.0.1:{port}/remote?code={vm.Remote.Code}");
        Rig.Wait(page);
        Assert.Contains(">Hide everything</button>", page.Result);
        Assert.DoesNotContain(">Privacy off<", page.Result);

        var live = http.PostAsync($"http://127.0.0.1:{port}/api/remote/command?code={vm.Remote.Code}",
            new StringContent("""{"action":"go-live"}""", Encoding.UTF8, "application/json"));
        Rig.Wait(live);
        Assert.True(live.Result.IsSuccessStatusCode);
        Rig.Until(() => vm.Badge == "LIVE", () => vm.Status);

        Assert.Equal(200, Send(vm, """{"action":"set-mic-muted","muted":true}""").StatusCode);
        Assert.True(rig.Service.Mixer.Microphone.IsMuted);
        Assert.Contains("Microphone muted", vm.Status);

        Assert.Equal(200, Send(vm, """{"action":"set-privacy-off","privacyOff":true}""").StatusCode);
        Assert.True(vm.IsHidden);
        Rig.Until(() => vm.IsEditing && vm.GoLive.CanExecute(null), () => vm.Status);
        Rig.Pump();
        Assert.Equal(StreamSessionController.PrivacyEndedMessage, vm.Status);

        Send(vm, """{"action":"go-live"}""");
        Rig.Until(() => vm.Badge == "LIVE", () => vm.Status);
        Assert.False(vm.IsHidden);
        Send(vm, """{"action":"stop"}""");
        Rig.Until(() => vm.IsEditing && vm.GoLive.CanExecute(null), () => vm.Status);

        var pairing = vm.Remote.Host.Pairing!;
        var server = vm.Remote.Host.Server!;
        Rig.Wait(vm.ShutdownAsync());
        Assert.True(pairing.IsRevoked);
        Assert.False(server.IsRunning);
    });

    [Fact]
    public void Remote_ExplainsABusyPort() => Run(rig =>
    {
        var blocker = new TcpListener(IPAddress.Loopback, 0);
        blocker.Start();
        try
        {
            rig.Advanced = RemoteRig(((IPEndPoint)blocker.LocalEndpoint).Port);
            var vm = rig.Open();
            vm.Remote.Toggle.Execute(null);
            Assert.False(vm.Remote.IsOn);
            Assert.Equal(RemoteViewModel.StartFailed, vm.Remote.Message);
            Assert.Equal(string.Empty, vm.Remote.Address);
        }
        finally { blocker.Stop(); }
    });

    [Fact]
    public async Task Dispatcher_BoundsWaitsAndReleasesOnDetach()
    {
        var queued = new List<Action>();
        // The dispatcher treats its creating thread as the UI thread and runs calls from it inline.
        // Own it from a separate thread, kept alive, so Task.Run below can never land on that thread.
        using var done = new ManualResetEventSlim();
        var made = new TaskCompletionSource<(BoundedUiDispatcher, BoundedUiDispatcher)>(TaskCreationOptions.RunContinuationsAsynchronously);
        var owner = DedicatedThread.Run(() =>
        {
            made.SetResult((new BoundedUiDispatcher(a => { lock (queued) queued.Add(a); }, TimeSpan.FromMilliseconds(50)),
                new BoundedUiDispatcher(_ => { })));
            done.Wait(TimeSpan.FromSeconds(20));
        });
        try
        {
            var (d, slow) = await made.Task;
            await CheckDispatcher(queued, d, slow);
        }
        finally
        {
            done.Set();
            await owner;
        }
    }

    private static async Task CheckDispatcher(List<Action> queued, BoundedUiDispatcher d, BoundedUiDispatcher slow)
    {
        var ran = false;
        var busy = await Assert.ThrowsAsync<RemoteControlUnavailableException>(() => Task.Run(() => d.Invoke(() => ran = true)));
        Assert.Contains("busy", busy.Message);
        queued[0]();
        Assert.False(ran);

        var waiting = Task.Run(() => slow.Invoke(() => 1));
        while (slow.WaitingCount == 0) await Task.Delay(5);
        slow.Detach();
        await Assert.ThrowsAsync<RemoteControlUnavailableException>(() => waiting.WaitAsync(TimeSpan.FromSeconds(2)));
    }

    [Fact]
    public void Replay_SavesAndIsClearedByHiding() => Run(rig =>
    {
        var vm = rig.OpenReady();
        rig.Service.Replay.SaveDirectoryOverride = rig.Dir;
        rig.Service.Replay.MuxerOverride = new StubReplayMp4Muxer();
        Assert.False(vm.SaveReplay.CanExecute(null));

        vm.IsReplayOn = true;
        vm.Advanced.ReplaySecondsText = "60"; vm.Advanced.Commit();
        Assert.Equal(60, rig.Service.Replay.Seconds);
        vm.Advanced.ReplaySecondsText = "999"; vm.Advanced.Commit();
        Assert.True(vm.Advanced.HasReplayError);
        Assert.Equal(60, rig.Service.Replay.Seconds);
        vm.Advanced.ReplaySecondsText = "45"; vm.Advanced.Commit();

        Rig.Wait(vm.Commands.SaveReplayAsync());
        Assert.StartsWith("Start streaming or recording to save a replay.", vm.Status);

        Rig.Wait(vm.ToggleSessionAsync());
        rig.Service.Replay.AdmitSyntheticSeconds(2);
        vm.SaveReplay.Execute(null);
        Assert.False(vm.SaveReplay.CanExecute(null));
        Rig.Until(() => vm.SaveReplay.CanExecute(null));
        Assert.StartsWith("Saved replay:", vm.Status);
        Assert.True(File.Exists(rig.Service.Replay.LastSavedPath));
        Assert.Equal(45, ConfigurationService.Load().ReplayBufferSeconds);

        rig.Service.Replay.AdmitSyntheticSeconds(2);
        vm.HideEverything.Execute(null);
        Assert.Equal(0, rig.Service.Replay.BufferedFrameCount);
    });

    [Fact]
    public void StudioMode_StagesThenShows() => Run(rig =>
    {
        var vm = rig.OpenReady();
        vm.IsStudioModeOn = true;
        Assert.True(rig.Service.Studio.IsEnabled);
        rig.Service.Studio.StagePreviewFrame(new byte[16], 2, 2);
        Assert.False(vm.ShowThisNow.CanExecute(null));
        Assert.True(vm.TryHotkey(HotkeyKey.F6, HotkeyKey.None));
        Assert.StartsWith("Choose a layout under Up next first.", vm.Status);

        vm.UpNext.Next = NamedLayoutCatalog.Get(NamedLayoutKind.ScreenAndCamera);
        Assert.Equal(NamedLayoutKind.Screen, rig.Service.Layouts.Current);
        Assert.True(vm.UpNext.ShowsScreen && vm.UpNext.ShowsCamera && !vm.UpNext.CameraFills);

        Assert.True(vm.TryHotkey(HotkeyKey.F7, HotkeyKey.None));
        Assert.True(vm.UpNext.CameraFills);
        Assert.Equal(NamedLayoutKind.Screen, rig.Service.Layouts.Current);

        vm.ShowThisNow.Execute(null);
        Assert.Equal(NamedLayoutKind.Camera, rig.Service.Layouts.Current);
        Assert.StartsWith("Now showing. Layout: Camera.", vm.Status);
        Assert.False(vm.ShowThisNow.CanExecute(null));

        vm.ChooseLayout(NamedLayoutKind.Screen);
        vm.HideEverything.Execute(null);
        Assert.False(vm.ShowThisNow.CanExecute(null));
        Assert.Equal("Everything is hidden", vm.UpNext.Message);

        vm.IsStudioModeOn = false;
        Assert.False(rig.Service.Studio.IsEnabled);
    });

    [Fact]
    public void SourcesAndMixer_StayInStepWithShortcuts() => Run(rig =>
    {
        var vm = rig.OpenReady();
        vm.IsStudioModeOn = true;
        var camera = NamedLayoutCatalog.Get(NamedLayoutKind.Camera);
        vm.SourcePanel.Layout = camera;
        Assert.Same(camera, vm.UpNext.Next);
        Assert.True(vm.ShowThisNow.CanExecute(null));

        var both = NamedLayoutCatalog.Get(NamedLayoutKind.ScreenAndCamera);
        vm.UpNext.Next = both;
        Assert.Same(both, vm.SourcePanel.Layout);
        vm.ShowThisNow.Execute(null);
        Rig.Pump();
        Assert.Same(both, vm.SourcePanel.Layout);

        var changed = false;
        vm.Sound.Channels[0].PropertyChanged += (_, _) => changed = true;
        vm.Commands.Surface.ToggleMute();
        Assert.True(changed);
        Assert.True(vm.Sound.Channels[0].IsMuted);

        vm.OpenSetupGuide.Execute(null);
        Assert.False(vm.TryHotkey(HotkeyKey.F7, HotkeyKey.None));
    });

    [Fact]
    public void RemoteLayout_WaitsInStudioMode() => Run(rig =>
    {
        rig.Advanced = RemoteRig(FreePort());
        var vm = rig.OpenReady();
        vm.Remote.Toggle.Execute(null);
        vm.IsStudioModeOn = true;
        var staged = Send(vm, """{"action":"apply-layout","layout":"Camera"}""");
        Assert.Equal(200, staged.StatusCode);
        Assert.Contains("\"upNext\":\"Camera\"", staged.BodyText);
        Assert.Equal(NamedLayoutKind.Screen, rig.Service.Layouts.Current);
        Assert.Equal(NamedLayoutKind.Camera, vm.UpNext.Staged!.Kind);

        Send(vm, """{"action":"take"}""");
        Assert.Equal(NamedLayoutKind.Camera, rig.Service.Layouts.Current);

        vm.IsStudioModeOn = false;
        Send(vm, """{"action":"apply-layout","layout":"Screen"}""");
        Assert.Equal(NamedLayoutKind.Screen, rig.Service.Layouts.Current);

        vm.IsStudioModeOn = true;
        vm.HideEverything.Execute(null);
        Send(vm, """{"action":"apply-layout","layout":"Camera"}""");
        Send(vm, """{"action":"take"}""");
        Assert.Equal(NamedLayoutKind.Camera, vm.UpNext.Staged!.Kind);
        Assert.Equal(NamedLayoutKind.Screen, rig.Service.Layouts.Current);
        Assert.True(vm.IsHidden);
    });

    [Fact]
    public void Hotkeys_RunValidateAndPersist() => Run(rig =>
    {
        var vm = rig.OpenReady();
        var w = new MainWindow(vm);
        var stop = WpfHotkeys.Translate(Key.System, Key.F10, ModifierKeys.None);
        Assert.Equal(new HotkeyChord(HotkeyKey.F10, HotkeyKey.None), stop);
        Assert.Equal(new HotkeyChord(HotkeyKey.M, HotkeyKey.Control | HotkeyKey.Shift),
            WpfHotkeys.Translate(Key.M, Key.None, ModifierKeys.Control | ModifierKeys.Shift));

        var mute = new HotkeyChord(HotkeyKey.F8, HotkeyKey.None);
        Assert.False(w.HandleHotkey(mute, w.KeyBox));
        Assert.False(w.HandleHotkey(mute, w.ServerUrlBox));
        Assert.False(w.HandleHotkey(mute, w.GoLiveButton, repeat: true));
        Assert.True(w.HandleHotkey(mute, w.GoLiveButton));
        Assert.True(rig.Service.Mixer.Microphone.IsMuted);

        vm.OpenSettings.Execute(null);
        Assert.False(w.HandleHotkey(mute, w.GoLiveButton));
        vm.Advanced.Hotkeys[2].Text = "F9"; vm.Advanced.Commit();
        Assert.True(vm.Advanced.HasHotkeyError);
        Assert.True(vm.GoLive.CanExecute(null));
        vm.Advanced.Hotkeys[2].Text = "Ctrl+M"; vm.Advanced.Commit();
        Assert.False(vm.Advanced.HasHotkeyError);
        vm.IsStudioModeOn = true;
        vm.CloseSettings.Execute(null);

        Assert.True(w.HandleHotkey(new HotkeyChord(HotkeyKey.M, HotkeyKey.Control), w.GoLiveButton));
        Assert.False(rig.Service.Mixer.Microphone.IsMuted);
        Assert.True(w.HandleHotkey(new HotkeyChord(HotkeyKey.F9, HotkeyKey.None), w.GoLiveButton));
        Rig.Until(() => vm.Badge == "LIVE", () => vm.Status);
        Assert.True(w.HandleHotkey(stop, w.GoLiveButton));
        Rig.Until(() => vm.IsEditing && vm.GoLive.CanExecute(null), () => vm.Status);
        w.Close();

        var again = rig.Open();
        Assert.True(again.IsStudioModeOn);
        Assert.True(rig.Service.Studio.IsEnabled);
        Assert.Equal("Ctrl+M", again.Advanced.Hotkeys[2].Text);
        again.Advanced.ResetHotkeys.Execute(null);
        Assert.Equal("F8", again.Advanced.Hotkeys[2].Text);
    });

    [Fact]
    public void TypedEntries_ApplyOnlyWhenFinished() => Run(rig =>
    {
        var vm = rig.OpenReady();
        var w = new MainWindow(vm);
        try
        {
            vm.IsSettingsOpen = vm.IsAdvancedOpen = vm.IsReplayOn = true;
            Layout(w);
            var box = MainWindow.Part<TextBox>(w.AdvancedHost, "ReplaySecondsBox")!;
            foreach (var draft in new[] { "4", "40", "400" }) box.Text = draft;
            box.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, box, null) { RoutedEvent = Keyboard.LostKeyboardFocusEvent });
            Assert.True(vm.Advanced.HasReplayError);
            Assert.Equal(30, rig.Service.Replay.Seconds);

            vm.OpenSettings.Execute(null);
            foreach (var draft in new[] { "C", "Ct", "Ctr", "Ctrl", "Ctrl+", "Ctrl+C" }) vm.Advanced.Hotkeys[0].Text = draft;
            // Escape closes Settings without moving focus first.
            vm.CloseOverlay.Execute(null);
            Assert.True(vm.Advanced.HasHotkeyError);
            Assert.Equal("F9", ConfigurationService.Load().HotkeyGoLive);
            Assert.False(vm.TryHotkey(HotkeyKey.C, HotkeyKey.None));

            vm.OpenSettings.Execute(null);
            vm.Advanced.Hotkeys[0].Text = "F5";
            vm.CloseOverlay.Execute(null);
            Assert.Equal("F5", ConfigurationService.Load().HotkeyGoLive);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void InvalidSavedHotkeys_DoNotBlockGoingLive() => Run(rig =>
    {
        ConfigurationService.Save(new StreamPreferences { HotkeyGoLive = "F10" });
        var vm = rig.OpenReady();
        Assert.True(vm.Advanced.HasHotkeyError);
        Assert.True(vm.GoLive.CanExecute(null));
    });

    private sealed class FakeUpdates : IAppUpdateSource
    {
        public bool Applied;
        public bool IsSupported => true;
        public string? PendingVersion => null;
        public Task<string?> DownloadNewerAsync(CancellationToken cancellationToken) => Task.FromResult<string?>("9.9.9");
        public void ApplyAfterExit(bool restart) => Applied = true;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Updates_ApplyOnlyWhenClosedIdle(bool live) => Run(rig =>
    {
        var source = new FakeUpdates();
        rig.Advanced = new AdvancedHost { Updater = new QuietUpdater(source, rig.Dir, () => false) };
        var vm = rig.OpenReady();
        Rig.Wait(vm.Maintenance.CheckForUpdatesAsync());
        Rig.Pump();
        Assert.Equal(QuietUpdater.ReadyStatus, vm.Maintenance.UpdateStatus);
        if (live)
        {
            Rig.Wait(vm.ToggleSessionAsync());
            Assert.False(vm.Maintenance.HasUpdateStatus);
        }

        Rig.Wait(vm.ShutdownAsync());
        Assert.Equal(!live, vm.Maintenance.Finish());
        Assert.Equal(!live, source.Applied);
    });

    private sealed class FakeRollback : IUpdateRollbackSource
    {
        public bool RolledBack, Discarded;
        public string? ReconcileRollback() => "0.6.0";
        public void RollbackAfterExit() => RolledBack = true;
        public void DiscardRollback() => Discarded = true;
        public void ValidateRollback() { }
        public bool RestorePending => false;
    }

    private static QuietUpdater Launch(Rig rig, FakeRollback rollback, bool safe = false)
    {
        var updater = new QuietUpdater(new FakeUpdates(), rig.Dir, () => false, rollback);
        Assert.False(MaintenanceViewModel.BeginLaunch(updater, rig.Dir, false, safe));
        rig.Advanced = new AdvancedHost { Updater = updater };
        return updater;
    }

    [Fact]
    public void Rollback_ClosesAndInstallsThePreviousVersion() => Run(rig =>
    {
        var rollback = new FakeRollback();
        Launch(rig, rollback);
        var vm = rig.Open();
        var w = new MainWindow(vm);
        Layout(w);
        var button = MainWindow.Part<Button>(w.UpdateHost, "RollBackButton")!;
        Assert.Equal(Visibility.Visible, button.Visibility);
        AssertInside(w, w.UpdateHost, w.Root);
        Check(w, w.UpdateHost, 1);
        Assert.Contains("0.6.0", vm.Maintenance.UpdateStatus);
        vm.Maintenance.RollBack.Execute(null);
        vm.Confirmation.Confirm.Execute(null);
        Rig.Wait(vm.ShutdownAsync());
        Assert.True(vm.Maintenance.Finish());
        Assert.True(rollback.RolledBack);
    });

    [Fact]
    public void CleanSession_DropsRollbackAndListsChecks() => Run(rig =>
    {
        var rollback = new FakeRollback();
        Launch(rig, rollback);
        var vm = rig.OpenReady();
        Rig.Wait(vm.Maintenance.CheckForUpdatesAsync());
        Rig.Wait(vm.ToggleSessionAsync());
        Assert.False(vm.Maintenance.CanRollBack);
        Rig.Wait(vm.ToggleSessionAsync());
        Rig.Pump();
        Assert.True(rollback.Discarded);
        Assert.Equal(QuietUpdater.CheckedStatus, vm.Maintenance.UpdateStatus);
        Assert.True(vm.Maintenance.HasPassedChecks);
    });

    [Fact]
    public void SafeMode_TurnsExtrasOffAndKeepsSettings() => Run(rig =>
    {
        ConfigurationService.Save(new StreamPreferences { ReplayBufferEnabled = true, StudioModeEnabled = true });
        var saved = File.ReadAllText(ConfigurationService.ConfigFilePath);
        try
        {
            Launch(rig, new FakeRollback(), safe: true);
            var vm = rig.Open();
            Assert.False(vm.IsReplayOn || vm.IsStudioModeOn);
            Assert.StartsWith(SafeMode.Status, vm.Maintenance.UpdateStatus);
            vm.OpenSettings.Execute(null);
            vm.IsReplayOn = true;
            vm.CloseSettings.Execute(null);
            Assert.Contains(SafeMode.ReadOnlyNotice, vm.Status);
            Assert.Equal(saved, File.ReadAllText(ConfigurationService.ConfigFilePath));
        }
        finally
        {
            SafeMode.MarkStarted();
            SafeMode.IsActive = false;
        }
    });

    [Fact]
    public void Reports_OpenTheFolderAndExplainFailure() => Run(rig =>
    {
        var ok = true;
        rig.Advanced = new AdvancedHost { OpenReports = () => ok };
        var vm = rig.Open();
        vm.Maintenance.OpenReports.Execute(null);
        Assert.Equal(string.Empty, vm.Maintenance.ReportsMessage);
        ok = false;
        vm.Maintenance.OpenReports.Execute(null);
        Assert.Contains("Could not open", vm.Maintenance.ReportsMessage);
    });

    [Fact]
    public void Licenses_ShowNoticesAndReturnToSettings() => Run(rig =>
    {
        Assert.False(rig.Open().OpenLicenses.CanExecute(null));
        Uri? opened = null;
        rig.Advanced = new AdvancedHost
        {
            LoadLicenses = () => new LicenseSet("Summary", "https://example.com/source", [new("One", "First"), new("Two", "Second")]),
            OpenLink = u => { opened = u; return true; }
        };
        var vm = rig.Open();
        vm.OpenSettings.Execute(null);
        vm.OpenLicenses.Execute(null);
        Assert.False(vm.IsSettingsEnabled);
        Assert.Equal("First", vm.Licenses.Text);
        vm.Licenses.Selected = vm.Licenses.Entries[1];
        Assert.Equal("Second", vm.Licenses.Text);
        vm.Licenses.OpenSource.Execute(null);
        Assert.Equal("example.com", opened?.Host);
        vm.CloseOverlay.Execute(null);
        Assert.True(vm.IsSettingsOpen && vm.IsSettingsEnabled);
        vm.CloseOverlay.Execute(null);
        Assert.False(vm.IsSettingsOpen);
    });

    [Fact]
    public void Licenses_LoadTheCoreNotices() => Run(rig =>
    {
        rig.Advanced = new AdvancedHost();
        var vm = rig.Open();
        var w = new MainWindow(vm);
        try
        {
            var catalog = ThirdPartyLicenses.Load();
            Assert.NotEmpty(catalog.Notices);
            vm.OpenSettings.Execute(null);
            Layout(w);
            Assert.Equal(Visibility.Visible, MainWindow.Part<Button>(w.AboutToolsHost, "LicensesButton")!.Visibility);
            vm.OpenLicenses.Execute(null);
            Layout(w);
            Assert.Equal(catalog.Summary, vm.Licenses.Summary);
            Assert.Equal(catalog.Notices.Select(n => n.Title), vm.Licenses.Entries.Select(e => e.Title));
            Assert.Equal(catalog.Notices[0].DisplayText, MainWindow.Part<TextBox>(w.LicensesHost, "LicenseBox")!.Text);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void Views_FitTheSmallWindowAndAreAccessible() => Run(rig =>
    {
        rig.Advanced = new AdvancedHost
        {
            RemoteBindAddress = "127.0.0.1", RemotePort = FreePort(),
            LoadLicenses = () => new LicenseSet("Summary", "https://example.com/source", [new("One", string.Join("\n", Enumerable.Repeat("Line", 400)))])
        };
        var vm = rig.Open();
        var w = new MainWindow(vm);
        try
        {
            vm.IsStudioModeOn = vm.IsReplayOn = true;
            vm.ChooseLayout(NamedLayoutKind.ScreenAndCamera);
            Layout(w);
            AssertInside(w, w.UpNextHost, w.Stage);
            AssertInside(w, w.ShowThisNowButton, w.Stage);
            AssertInside(w, w.SaveReplayButton, w.Stage);
            Check(w, w.UpNextHost, 1);

            vm.OpenRemote.Execute(null);
            vm.Remote.Toggle.Execute(null);
            Layout(w);
            AssertInside(w, MainWindow.Part<Border>(w.RemoteHost, "Card")!, w.Root);
            Assert.Equal(vm.Remote.Code, MainWindow.Part<TextBlock>(w.RemoteHost, "CodeText")!.Text);
            Check(w, w.RemoteHost, 4);
            vm.CloseOverlay.Execute(null);

            vm.IsSettingsOpen = vm.IsAdvancedOpen = true;
            Layout(w);
            Check(w, w.AdvancedHost, 10);
            Check(w, w.AboutToolsHost, 2);

            vm.OpenLicenses.Execute(null);
            Layout(w);
            AssertInside(w, MainWindow.Part<Border>(w.LicensesHost, "Card")!, w.Root);
            Assert.True(MainWindow.Part<TextBox>(w.LicensesHost, "LicenseBox")!.ActualHeight > 150);
            Check(w, w.LicensesHost, 5);
        }
        finally { w.Close(); }
    });

    private static void Layout(MainWindow w)
    {
        for (var i = 0; i < 2; i++)
        {
            Rig.Pump();
            w.Root.Measure(new Size(864, 600));
            w.Root.Arrange(new Rect(0, 0, 864, 600));
            w.Root.UpdateLayout();
        }
    }

    private static void AssertInside(MainWindow w, FrameworkElement inner, FrameworkElement outer)
    {
        Rect B(FrameworkElement e) => e.TransformToAncestor(w.Root).TransformBounds(new Rect(e.RenderSize));
        Assert.True(inner.ActualWidth > 0 && inner.ActualHeight > 0);
        var bounds = B(outer);
        bounds.Inflate(1, 1);
        Assert.True(bounds.Contains(B(inner)), $"{B(inner)} is outside {bounds}");
    }

    private static void Check(MainWindow w, DependencyObject root, int atLeast)
    {
        var all = Descendants(root).ToList();
        var controls = all.OfType<Control>().Where(c => c is Button or CheckBox or ComboBox or TextBox).ToList();
        Assert.True(controls.Count >= atLeast, $"Only {controls.Count} controls");
        foreach (var c in controls)
        {
            Assert.False(string.IsNullOrWhiteSpace(UIElementAutomationPeer.CreatePeerForElement(c).GetName()), $"{c.GetType().Name} has no name");
            Assert.Same(w.FindResource("FocusRing"), c.FocusVisualStyle);
        }

        Assert.All(all.OfType<Region>(), r => Assert.False(string.IsNullOrEmpty(AutomationProperties.GetName(r))));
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
