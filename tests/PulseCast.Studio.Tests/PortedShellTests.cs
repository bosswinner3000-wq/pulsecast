using System.Diagnostics;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using PulseCast.App.Capture;
using PulseCast.App.Services;
using PulseCast.App.Tests.Fakes;
using PulseCast.Studio.Theme;
using PulseCast.Studio.ViewModels;
using Xunit;
using static PulseCast.Studio.Tests.Ported;

namespace PulseCast.Studio.Tests;

/// <summary>Outputs, sound, layout, guide, theme, and update regressions.</summary>
[Collection("WPF")]
public class PortedShellTests
{
    private static Color C(Brush b) => ((SolidColorBrush)b).Color;
    private static Color Palette(bool light, string name) => C((Brush)ThemeManager.LoadPalette(light)[name + "Brush"]);

    [Fact]
    public void DarkTheme_KeepsTheTealIdentity() => Sta.Run(() =>
    {
        Assert.Equal(Color.FromRgb(51, 211, 192), Palette(false, "Accent"));
        Assert.Equal(Color.FromRgb(17, 24, 31), Palette(false, "Background"));
    });

    [Fact]
    public void Guide_ReadsLiveStepTextAndFollowsTheTheme() => Run(rig =>
    {
        var vm = rig.Open(app: true);
        var w = new MainWindow(vm);
        Layout(w);
        var g = w.GuideView;
        string Read(UIElement e) => UIElementAutomationPeer.CreatePeerForElement(e).GetName();
        Assert.Equal(vm.Guide.Title, Read(g.StepTitle));
        Assert.Contains(Descendants(g.Card).OfType<TextBlock>(), t => Read(t) == "Step 1 of 3");
        vm.Guide.Next.Execute(null);
        Layout(w);
        Assert.Equal(vm.Guide.Title, Read(g.StepTitle));
        Assert.Contains(Descendants(g.Card).OfType<TextBlock>(), t => Read(t) == "Step 2 of 3");
        Assert.Equal("Skip setup guide", Read(g.SkipButton));

        foreach (var light in new[] { false, true })
        {
            vm.IsLightTheme = light;
            Layout(w);
            Assert.Equal(Palette(light, "Surface"), C(g.Card.Background));
            Assert.Equal(Palette(light, "Accent"), C(g.NextButton.Background));
        }
        w.Close();
    });

    [Theory]
    [InlineData(1084, 720)]
    [InlineData(1264, 680)]
    [InlineData(864, 600)]
    public void MainControls_StayReachableAndThePreviewLeads(int width, int height) => Run(rig =>
    {
        var w = new MainWindow(rig.Open());
        Layout(w, width, height);
        Assert.True(Bounds(w, w.SourcesBody).Contains(Bounds(w, w.PickScreenButton)));
        Assert.True(Bounds(w, w.SourcesBody).Contains(Bounds(w, w.SourcesEditor.LayoutBox)));
        Assert.True(Bounds(w, w.SourcesBody).Contains(Bounds(w, w.SourcesEditor.AddButton)));
        Assert.True(Bounds(w, w.DestinationPanel).Contains(Bounds(w, w.GoLiveButton)));
        Assert.True(w.Stage.ActualHeight >= height * 0.4, $"Stage is {w.Stage.ActualHeight} of {height}");
        Assert.True(w.Stage.ActualHeight > w.Mixer.ActualHeight);
        Assert.True(w.Stage.ActualWidth > w.SourcesPanel.ActualWidth);
        w.Close();
    });

    [Fact]
    public void Destinations_OfferEveryOutputAndSaveACopy() => Run(rig =>
    {
        var vm = rig.Open();
        var w = new MainWindow(vm);
        Layout(w);
        Assert.Equal("Go live", w.GoLiveButton.Content);
        var items = w.DestinationBox.Items.Cast<string>().ToList();
        Assert.Contains(OutputDestination.RecordToThisPc, items);
        Assert.Contains(OutputDestination.CustomSrt, items);
        Assert.Contains(OutputDestination.CustomWhip, items);
        Check(w, "Save a copy on this PC").IsChecked = true;
        Assert.True(vm.SaveCopy);
        Assert.Contains("Recording file:", vm.Summary);
        w.Close();
    });

    [Fact]
    public void SecondDestination_ListsOutputsLanesAndNotes() => Run(rig =>
    {
        var vm = rig.Open();
        var w = new MainWindow(vm);
        vm.IsSettingsOpen = vm.IsAdvancedOpen = true;
        Layout(w);
        var box = Descendants(w.Root).OfType<ComboBox>().Single(c => ReferenceEquals(c.ItemsSource, vm.AlsoDestinations));
        var items = box.Items.Cast<string>().ToList();
        Assert.Equal(DualOutput.Off, items[0]);
        Assert.Contains(OutputDestination.Twitch, items);
        Assert.Contains(OutputDestination.CustomSrt, items);
        Assert.DoesNotContain(items, i => i.Contains("Dual RTMP", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("Landscape", vm.PrimaryLaneStatus, StringComparison.OrdinalIgnoreCase);

        box.SelectedItem = OutputDestination.YouTube;
        Layout(w);
        var shown = Descendants(w.Root).OfType<TextBlock>().Select(t => t.Text).ToList();
        Assert.Contains(vm.AlsoNote, shown);
        Assert.Contains("haven't been fully tested", vm.AlsoNote, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("PulseCast Dev", vm.AlsoNote);
        Assert.Contains("Vertical", vm.LaneStatus, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(vm.LaneStatus, shown);
        Assert.Equal(Visibility.Visible, w.AlsoDetails.Visibility);

        box.SelectedItem = OutputDestination.RecordToThisPc;
        Layout(w);
        Assert.Equal(Visibility.Collapsed, w.AlsoDetails.Visibility);
        Assert.Contains("vertical version", vm.AlsoNote, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Vertical", vm.LaneStatus, StringComparison.OrdinalIgnoreCase);

        box.SelectedItem = OutputDestination.YouTube;
        Layout(w);
        Assert.Equal(Visibility.Visible, w.AlsoDetails.Visibility);
        Assert.Contains("haven't been fully tested", vm.AlsoNote, StringComparison.OrdinalIgnoreCase);
        w.Close();
    });

    [Fact]
    public void SecondOutputFailure_LeavesTheMainOutputRunning() => Run(rig =>
    {
        var vm = rig.OpenReady();
        vm.AlsoSendTo = OutputDestination.LocalTest;
        vm.AlsoStreamKey = "second-dummy-key";
        Rig.Wait(vm.ToggleSessionAsync());
        Rig.Until(() => rig.Service.Lanes.Also is { Status: StreamStatus.Running }, () => vm.Status);
        rig.Service.Lanes.Also!.SetFailed("refused second-dummy-key");
        Rig.Until(() => vm.LaneStatus.Contains("Failed") && vm.Status.Contains(vm.LaneStatus), () => vm.Status);
        Assert.DoesNotContain("second-dummy-key", vm.Status);
        Assert.Equal(StreamStatus.Running, rig.Service.Lanes.Primary.Status);
        Assert.True(vm.IsRunning);
    });

    [Fact]
    public void Sound_StartsPlainAndSurvivesLayoutChanges() => Run(rig =>
    {
        var vm = rig.Open();
        var (mic, desk) = (vm.Sound.Channels[0], vm.Sound.Channels[1]);
        var mixer = rig.Service.Mixer;
        Assert.Equal(("Microphone", "Computer sound"), (mic.Name, desk.Name));
        Assert.All(vm.Sound.Channels, c =>
        {
            Assert.False(c.IsMonitored || c.ReduceNoise || c.ClearerVoice || c.EvenOutVolume);
            Assert.Equal(0, c.Meter);
            Assert.Equal("Sync: Not measured yet", c.SyncStatus);
            Assert.False(c.HasSyncStatus);
            Assert.Contains("headphones", c.MonitorHelp, StringComparison.OrdinalIgnoreCase);
        });
        Assert.False(vm.Sound.AreFiltersOpen);

        mic.Volume = 40;
        desk.Volume = 70;
        mic.IsMuted = true;
        mic.DelayText = "18";
        desk.DelayText = "-7";
        mic.ReduceNoise = mic.EvenOutVolume = desk.ClearerVoice = true;
        vm.SourcePanel.Layout = vm.SourcePanel.Layouts[^1];
        vm.Sound.Refresh();

        Assert.Equal(0.4f, mixer.Microphone.Level, 2);
        Assert.Equal(0.7f, mixer.Desktop.Level, 2);
        Assert.True(mixer.Microphone.IsMuted && !mixer.Desktop.IsMuted);
        Assert.Equal(18, mixer.Microphone.ManualSyncOffsetMs);
        Assert.Equal(-7, mixer.Desktop.ManualSyncOffsetMs);
        Assert.True(mixer.Microphone.NoiseReductionEnabled && mixer.Microphone.CompressorEnabled && mixer.Desktop.EqEnabled);
        Assert.Equal(40, mic.Volume);
        Assert.True(mic.IsMuted);
        Assert.Equal("18", mic.DelayText);
    });

    private sealed class Updates : IAppUpdateSource
    {
        public bool IsSupported => true;
        public string? PendingVersion => null;
        public Task<string?> DownloadNewerAsync(CancellationToken cancellationToken) => Task.FromResult<string?>("9.9.9");
        public void ApplyAfterExit(bool restart) { }
    }

    private sealed class Rollback(string? previous) : IUpdateRollbackSource
    {
        public bool Discarded;
        public string? ReconcileRollback() => previous;
        public void RollbackAfterExit() { }
        public void DiscardRollback() => Discarded = true;
        public void ValidateRollback() { }
        public bool RestorePending => false;
    }

    private static ShellViewModel WithUpdates(Rig rig, Rollback rollback, StreamService? service = null)
    {
        var updater = new QuietUpdater(new Updates(), rig.Dir, () => false, rollback);
        Assert.False(MaintenanceViewModel.BeginLaunch(updater, rig.Dir, false, false));
        rig.Advanced = new AdvancedHost { Updater = updater, LoadLicenses = () => null };
        var vm = rig.Open(service: service);
        Rig.Wait(vm.Maintenance.CheckForUpdatesAsync());
        vm.Destination = OutputDestination.LocalTest;
        vm.Input = ShellViewModel.TestInput;
        vm.StreamKey = Rig.Key;
        return vm;
    }

    private static StreamService Service(Rig rig, Func<ProcessStartInfo, Process> start) => new(start)
    {
        FfmpegPath = Path.Combine(rig.Dir, "ffmpeg.exe"),
        GracefulQuitDeadline = TimeSpan.FromMilliseconds(200),
        ForcedExitDeadline = TimeSpan.FromSeconds(2),
        DrainDeadline = TimeSpan.FromMilliseconds(200)
    };

    [Fact]
    public void NoRollback_HidesTheButton() => Run(rig =>
    {
        var vm = WithUpdates(rig, new Rollback(null));
        var w = new MainWindow(vm);
        Layout(w);
        Assert.True(vm.Maintenance.HasUpdateStatus);
        Assert.Equal(Visibility.Collapsed, MainWindow.Part<Button>(w.UpdateHost, "RollBackButton")!.Visibility);
        Assert.False(vm.Maintenance.RollBack.CanExecute(null));
        w.Close();
    });

    [Fact]
    public void StopRightAfterEncoderExit_KeepsRollback() => Run(rig =>
    {
        Process? process = null;
        var rollback = new Rollback("0.6.0");
        var vm = WithUpdates(rig, rollback, Service(rig, _ => process = MockHardwareHarness.CreateIdleProcess()));
        Rig.Wait(vm.ToggleSessionAsync());
        Assert.Equal(StreamStatus.Running, rig.Service.Status);
        using var encoder = Process.GetProcessById(process!.Id);
        encoder.Kill(entireProcessTree: true);
        encoder.WaitForExit();
        Rig.Wait(vm.ToggleSessionAsync());
        Rig.Pump();
        Assert.False(rollback.Discarded);
    });

    [Fact]
    public void ClosingWhileReconnecting_DefersTheUpdate() => Run(rig =>
    {
        var service = Service(rig, info => MockHardwareHarness.CreateRedirectedProcess(info, "exit -10053", "exit 1"));
        service.AutoRepublishOnRtmpDisconnect = true;
        service.RepublishBackoff = TimeSpan.FromSeconds(20);
        var vm = WithUpdates(rig, new Rollback(null), service);
        var w = new MainWindow(vm);
        Rig.Wait(vm.ToggleSessionAsync());
        Rig.Until(() => service.Status == StreamStatus.Reconnecting, () => vm.Status);
        Rig.Wait(Task.Delay(1000));
        Close(vm, w);
        Assert.False(vm.Maintenance.Finish());
    });
}
