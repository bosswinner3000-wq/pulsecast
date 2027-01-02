using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using PulseCast.App.Capture;
using PulseCast.App.Models;
using PulseCast.App.Services;
using PulseCast.App.Tests.Fakes;
using PulseCast.Studio.ViewModels;
using Xunit;

namespace PulseCast.Studio.Tests;

internal sealed class Rig : IDisposable
{
    public const string Key = "studio-dummy-key";
    private readonly string _dir;
    private readonly string _stub;
    private readonly List<ShellViewModel> _models = [];

    public Rig()
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        _stub = MockHardwareHarness.CreateStubFfmpeg(out _dir);
        AppDataPaths.UseDirectoryForTests(_dir);
        StreamKeyStore.ResetForTests();
    }

    public StreamService Service { get; private set; } = null!;
    public string Dir => _dir;
    public AdvancedHost Advanced { get; set; } = new() { LoadLicenses = () => null, OpenReports = () => true, RemoteBindAddress = "127.0.0.1" };
    public List<string[]> Launches { get; } = [];
    public PickedSource NextPick { get; set; } = Pick(CaptureSelectionOutcome.Selected);

    public static PickedSource Pick(CaptureSelectionOutcome outcome) => outcome == CaptureSelectionOutcome.Selected
        ? new(new(outcome, "Fake display", "test", null),
            new CaptureSourceChoice(64, 36, (_, mixer) => new CaptureSession(new FakeVideoCaptureSource(64, 36, 10, 20, 30), null, null, mixer: mixer)))
        : new(new(outcome, null, null, "Picker said " + outcome), null);

    private readonly List<Stream> _pipes = [];

    public ShellViewModel Open(bool failLaunch = false, bool capture = false, bool app = false, StreamService? service = null, bool developer = true)
    {
        Service = service ?? (failLaunch
            ? new StreamService(_ => throw new InvalidOperationException("launch failed for " + Key)) { FfmpegPath = _stub }
            : MockHardwareHarness.CreateIdleService(_stub, Launches, capture ? _pipes : null));
        Service.EncoderProbe = new FfmpegProbe(new FakeFfmpegProbeRunner(["h264_mf"]));
        var dispatcher = Dispatcher.CurrentDispatcher;
        var vm = new ShellViewModel(Service, new SessionHost
        {
            Post = a => dispatcher.BeginInvoke(a),
            PickSource = () => Task.FromResult(NextPick),
            CaptureSupported = () => true,
            Advanced = Advanced,
            SaveLayouts = app,
            OpenGuideOnFirstRun = app,
            DeveloperOptions = developer
        });
        _models.Add(vm);
        return vm;
    }

    public ShellViewModel OpenReady(bool failLaunch = false)
    {
        var vm = Open(failLaunch);
        vm.Destination = OutputDestination.LocalTest;
        vm.Input = ShellViewModel.TestInput;
        vm.StreamKey = Key;
        return vm;
    }

    public static void Wait(Task task) { Until(() => task.IsCompleted); task.GetAwaiter().GetResult(); }

    public static void Until(Func<bool> done, Func<string>? why = null)
    {
        var clock = Stopwatch.StartNew();
        while (!done())
        {
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), "Timed out. " + why?.Invoke());
            Pump();
            Thread.Sleep(10);
        }
    }

    public static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);

    public void Dispose()
    {
        foreach (var vm in _models) Wait(vm.ShutdownAsync());
        foreach (var pipe in _pipes) PipeTestIo.Close(pipe);
        StreamKeyStore.ResetForTests();
        AppDataPaths.UseDirectoryForTests(AppContext.BaseDirectory);
        MockHardwareHarness.DeleteQuietly(_dir);
    }
}

[Collection("WPF")]
public class SessionTests
{
    private static void Run(Action<Rig> test) => Sta.Run(() =>
    {
        using var rig = new Rig();
        test(rig);
    });

    [Fact]
    public void GoLiveAndStop_DriveTheEngine() => Run(rig =>
    {
        var vm = rig.Open();
        Assert.True(vm.UsesScreen);
        Assert.False(vm.GoLive.CanExecute(null));
        Assert.Equal("Enter your stream key to go live.", vm.Status);
        vm.StreamKey = Rig.Key;
        Assert.Equal("Choose a screen or window to share.", vm.Status);
        vm.Input = ShellViewModel.TestInput;
        Assert.True(vm.GoLive.CanExecute(null));

        Rig.Wait(vm.ToggleSessionAsync());
        Assert.Equal(StreamStatus.Running, rig.Service.Status);
        Assert.Equal("Stop streaming", vm.GoLiveLabel);
        Assert.Equal("LIVE", vm.Badge);
        Assert.Equal("You are live on your server.", vm.Status);
        Assert.False(vm.IsEditing);

        Rig.Wait(vm.ToggleSessionAsync());
        Rig.Pump();
        Assert.Equal(StreamStatus.Stopped, rig.Service.Status);
        Assert.Equal("Go live", vm.GoLiveLabel);
        Assert.False(vm.HasBadge);
        Assert.True(vm.GoLive.CanExecute(null));
        Assert.DoesNotContain(Rig.Key, File.ReadAllText(ConfigurationService.ConfigFilePath));
    });

    [Fact]
    public void FailedStart_ShowsRedactedErrorAndAllowsRetry() => Run(rig =>
    {
        var vm = rig.OpenReady(failLaunch: true);
        Rig.Wait(vm.ToggleSessionAsync());
        Rig.Pump();
        Assert.True(vm.IsEditing);
        Assert.DoesNotContain(Rig.Key, vm.Status);
        Assert.DoesNotContain("Ready", vm.Status);
        Assert.True(vm.GoLive.CanExecute(null));
    });

    [Fact]
    public void HideEverything_CoversPreviewAtOnceAndEndsTheStream() => Run(rig =>
    {
        var vm = rig.OpenReady();
        var w = new MainWindow(vm);
        Rig.Wait(vm.ToggleSessionAsync());
        rig.Service.Preview.Publish(new byte[16 * 9 * 4], 16, 9);
        Rig.Until(() => w.Preview.HasFrame);
        Assert.Equal(Visibility.Collapsed, w.PreviewMessage.Visibility);

        vm.HideEverything.Execute(null);
        Assert.False(w.Preview.HasFrame);
        Assert.Null(w.Preview.Source);
        Assert.Equal("Everything is hidden", vm.PreviewMessage);

        Rig.Until(() => vm.IsEditing && vm.GoLive.CanExecute(null), () => vm.Status);
        Rig.Pump();
        Assert.Equal(StreamStatus.Stopped, rig.Service.Status);
        Assert.Equal("Stream ended. Everything is hidden.", vm.Status);
        rig.Service.Preview.Publish(new byte[16 * 9 * 4], 16, 9);
        Rig.Pump();
        Assert.False(w.Preview.HasFrame);

        Rig.Wait(vm.ToggleSessionAsync());
        Assert.False(vm.IsHidden);
        Assert.False(rig.Service.Preview.IsPrivacyCoverVisible);
        w.Close();
        Rig.Wait(vm.ShutdownAsync());
        Assert.Equal(StreamStatus.Stopped, rig.Service.Status);
    });

    [Fact]
    public void CapturedFrames_ReachThePreview() => Run(rig =>
    {
        var vm = rig.Open(capture: true);
        var w = new MainWindow(vm);
        w.KeyBox.Password = Rig.Key;
        Rig.Wait(vm.PickScreenAsync());
        Rig.Until(() => w.Preview.HasFrame, () => vm.Status);
        Assert.True(rig.Service.IsPreviewing);
        Assert.False(vm.IsRunning);
        Assert.False(vm.HasBadge);
        Assert.Empty(rig.Launches);
        Rig.Wait(vm.ToggleSessionAsync());
        Assert.Equal(StreamStatus.Running, rig.Service.Status);
        Rig.Until(() => w.Preview.HasFrame, () => vm.Status);
        vm.HideEverything.Execute(null);
        Assert.False(w.Preview.HasFrame);
        Rig.Until(() => vm.IsEditing && vm.GoLive.CanExecute(null), () => vm.Status);
        Assert.False(w.Preview.HasFrame);
        w.Close();
    });

    [Fact]
    public void Preview_BeforeGoingLive_HidesAndCloses() => Run(rig =>
    {
        var vm = rig.Open();
        Rig.Wait(vm.PickScreenAsync());
        Rig.Until(() => rig.Service.IsPreviewing);
        vm.HideEverything.Execute(null);
        Assert.True(rig.Service.Preview.IsPrivacyCoverVisible);
        Rig.Until(() => !rig.Service.IsPreviewing);
        Rig.Pump();
        Assert.StartsWith("Everything is hidden.", vm.Status);

        vm = rig.Open();
        Rig.Wait(vm.PickScreenAsync());
        Rig.Until(() => rig.Service.IsPreviewing);
        Rig.Wait(vm.ShutdownAsync());
        Assert.False(rig.Service.IsPreviewing);

        vm = rig.Open();
        Rig.Wait(vm.PickScreenAsync());
        Rig.Until(() => rig.Service.IsPreviewing);
        ((FakeVideoCaptureSource)rig.Service.PreviewSession!.Video!).CloseSource();
        Rig.Until(() => vm.PreviewMessage.StartsWith("Preview stopped"), () => vm.PreviewMessage);
    });

    [Fact]
    public void HideEverything_DuringStartup_EndsTheSession() => Run(rig =>
    {
        var vm = rig.OpenReady();
        var start = vm.ToggleSessionAsync();
        Assert.True(vm.IsRunning);
        vm.HideEverything.Execute(null);
        Rig.Wait(start);
        Rig.Until(() => vm.IsEditing && vm.GoLive.CanExecute(null), () => vm.Status);
        Rig.Pump();
        Assert.True(vm.IsHidden);
        Assert.Equal(StreamStatus.Stopped, rig.Service.Status);
        Assert.Equal(StreamSessionController.PrivacyEndedMessage, vm.Status);
    });

    [Fact]
    public void HideEverything_WhileIdle_CoversTheEnginePreview() => Run(rig =>
    {
        var vm = rig.OpenReady();
        vm.HideEverything.Execute(null);
        Assert.True(rig.Service.Preview.IsPrivacyCoverVisible);
        Assert.False(vm.HideEverything.CanExecute(null));
        Assert.StartsWith("Everything is hidden.", vm.Status);
    });

    [Fact]
    public void Quality_DropsOnlyAfterAClick() => Run(rig =>
    {
        var vm = rig.OpenReady();
        Rig.Wait(vm.ToggleSessionAsync());
        vm.ApplyHealth(new StreamHealthWarning(StreamHealthKind.EncoderOverload, "Your PC is struggling.", "Lower video quality"));
        Assert.True(vm.IsStepDownVisible);
        Assert.Contains("struggling", vm.Status);
        Assert.Equal(6000, vm.Quality!.Kbps);

        vm.LowerQuality.Execute(null);
        Assert.InRange(vm.Quality!.Kbps, 500, 5999);
        Assert.False(vm.LowerQuality.CanExecute(null));
        Rig.Wait(vm.ToggleSessionAsync());
        Assert.False(vm.IsStepDownVisible);
    });

    [Fact]
    public void Picker_KeepsSourceOnCancelAndClearsOnDenial() => Run(rig =>
    {
        var vm = rig.Open();
        vm.StreamKey = Rig.Key;
        Rig.Wait(vm.PickScreenAsync());
        Assert.Equal("Fake display", vm.SourceLabel);
        Assert.True(vm.GoLive.CanExecute(null));

        rig.NextPick = Rig.Pick(CaptureSelectionOutcome.Canceled);
        Rig.Wait(vm.PickScreenAsync());
        Assert.True(vm.GoLive.CanExecute(null));

        rig.NextPick = Rig.Pick(CaptureSelectionOutcome.Denied);
        Rig.Wait(vm.PickScreenAsync());
        Assert.False(vm.GoLive.CanExecute(null));
        Assert.Contains("Denied", vm.Status);
    });

    [Fact]
    public void Destination_AppliesCoreRules() => Run(rig =>
    {
        var vm = rig.Open();
        vm.Destination = OutputDestination.Twitch;
        Assert.Equal(OutputDestination.SuggestedServerUrl(OutputDestination.Twitch), vm.ServerUrl);
        Assert.False(vm.IsServerUrlVisible);
        vm.Destination = OutputDestination.CustomWhip;
        Assert.True(vm.IsServerUrlVisible);
        Assert.Contains("WHIP", vm.KeyLabel);
        vm.Destination = OutputDestination.RecordToThisPc;
        Assert.False(vm.IsStreaming);
        Assert.Equal("Start recording", vm.GoLiveLabel);
        vm.AlsoSendTo = OutputDestination.YouTube;
        Assert.Equal(OutputDestination.SuggestedServerUrl(OutputDestination.YouTube), vm.AlsoServerUrl);
        vm.BitrateText = "abc";
        Assert.Contains("Bitrate", vm.Status);
    });

    [Fact]
    public void OtherPlatform_ClearsPresetsAndKeepsTypedAddresses() => Run(rig =>
    {
        var vm = rig.Open();
        var w = new MainWindow(vm);
        Rig.Pump();
        Assert.Equal(Visibility.Collapsed, w.ServerUrlHintText.Visibility);
        w.DestinationBox.SelectedItem = "Other platform";
        Rig.Pump();
        Assert.Equal(string.Empty, w.ServerUrlBox.Text);
        Assert.True(vm.IsServerUrlVisible);
        Assert.Equal(Visibility.Visible, w.ServerUrlHintText.Visibility);
        Assert.Equal("Enter your server address to go live.", vm.Status);

        vm.Destination = OutputDestination.Twitch;
        vm.ServerUrl = "rtmps://ingest.example.com/live";
        vm.Destination = OutputDestination.CustomRtmp;
        Assert.Equal("rtmps://ingest.example.com/live", vm.ServerUrl);

        vm.AlsoSendTo = OutputDestination.YouTube;
        vm.AlsoSendTo = OutputDestination.CustomRtmp;
        Assert.Equal(string.Empty, vm.AlsoServerUrl);
        Assert.True(vm.HasAlsoServerUrlHint);
        w.Close();
    });

    [Fact]
    public void OtherPlatform_LoadsLegacyChoiceWithoutClearing() => Run(rig =>
    {
        File.WriteAllText(ConfigurationService.ConfigFilePath,
            """{"ServerUrl":"rtmp://localhost/live","Destination":"Custom RTMP / RTMPS","Platform":"Custom","AlsoSendTo":"Custom RTMP / RTMPS","AlsoServerUrl":"rtmp://localhost/live"}""");
        var vm = rig.Open();
        var w = new MainWindow(vm);
        Rig.Pump();
        Assert.Equal("Other platform", w.DestinationBox.SelectedItem);
        Assert.Equal("rtmp://localhost/live", w.ServerUrlBox.Text);
        Assert.Equal("Other platform", vm.AlsoSendTo);
        Assert.Equal("rtmp://localhost/live", vm.AlsoServerUrl);
        w.Close();
    });

    [Fact]
    public void SavedKeys_AreOptInAndSurviveRelaunch() => Run(rig =>
    {
        var vm = rig.Open();
        Assert.False(vm.RememberKey);
        vm.StreamKey = Rig.Key;
        Assert.False(StreamKeyStore.MayExist(StreamKeySlot.Primary));
        vm.RememberKey = true;
        vm.AlsoSendTo = OutputDestination.YouTube;
        vm.AlsoStreamKey = "second-dummy-key";
        vm.RememberAlsoKey = true;
        vm.IsAdvancedOpen = true;
        vm.OpenSettings.Execute(null);
        vm.CloseSettings.Execute(null);
        Assert.DoesNotContain(Rig.Key, File.ReadAllText(ConfigurationService.ConfigFilePath));

        var again = rig.Open();
        var w = new MainWindow(again);
        Assert.Equal(Rig.Key, w.KeyBox.Password);
        Assert.Equal("second-dummy-key", w.AlsoKeyBox.Password);
        Assert.True(again.IsAdvancedOpen);
        Assert.False(ConfigurationService.Load().FirstRunCompleted);

        w.KeyBox.Password = "edited-dummy-key";
        Assert.Equal("edited-dummy-key", StreamKeyStore.TryLoad(StreamKeySlot.Primary).Key);
        again.RememberKey = false;
        Assert.False(StreamKeyStore.MayExist(StreamKeySlot.Primary));
        w.Close();
    });

    [Fact]
    public void UnreadableSettings_KeepSavedKeys() => Run(rig =>
    {
        Assert.True(StreamKeyStore.TrySave(StreamKeySlot.Primary, Rig.Key, out _));
        File.WriteAllText(ConfigurationService.ConfigFilePath, "{ broken");
        var vm = rig.Open();
        Assert.True(vm.RememberKey);
        Assert.Equal(Rig.Key, vm.StreamKey);
        Assert.Contains("Could not read preferences", vm.Status);

        vm.RememberKey = false;
        Assert.True(vm.RememberKey);
        vm.OpenSettings.Execute(null);
        vm.CloseSettings.Execute(null);
        Assert.Equal("{ broken", File.ReadAllText(ConfigurationService.ConfigFilePath));
        Assert.True(StreamKeyStore.MayExist(StreamKeySlot.Primary));
    });

    [Fact]
    public void Settings_KeepValuesThisScreenDoesNotEdit() => Run(rig =>
    {
        ConfigurationService.Save(new StreamPreferences { ReplayBufferEnabled = true, HotkeyGoLive = "F5", BitrateKbps = 3200 });
        var vm = rig.Open();
        Assert.Equal(3200, vm.Quality!.Kbps);
        vm.Quality = vm.Qualities.First(q => q.Kbps == 2500);
        vm.OpenSettings.Execute(null);
        vm.CloseSettings.Execute(null);
        var saved = ConfigurationService.Load();
        Assert.Equal(2500, saved.BitrateKbps);
        Assert.True(saved.ReplayBufferEnabled);
        Assert.Equal("F5", saved.HotkeyGoLive);
    });

    [Fact]
    public void Discovery_FallsBackToAuto() => Run(rig =>
    {
        ConfigurationService.Save(new StreamPreferences { Encoder = EncoderLabels.Nvenc });
        var vm = rig.Open();
        Rig.Wait(vm.DiscoverDevicesAsync());
        Assert.Equal(EncoderLabels.Auto, vm.Encoder);
        Assert.DoesNotContain(EncoderLabels.Nvenc, vm.Encoders);
        Assert.NotEmpty(vm.Microphones);
    });

    [Fact]
    public void Discovery_KeepsLaunchWarnings() => Run(rig =>
    {
        File.WriteAllText(ConfigurationService.ConfigFilePath, "{ broken");
        var vm = rig.Open();
        Rig.Wait(vm.DiscoverDevicesAsync());
        Assert.Contains("Could not read preferences", vm.Status);
    });

    [Fact]
    public void CaptureSetupError_StaysVisible() => Run(rig =>
    {
        rig.NextPick = new PickedSource(new(CaptureSelectionOutcome.Selected, "Fake display", "test", null),
            new CaptureSourceChoice(64, 36, (_, _) => throw new InvalidOperationException("Display went away")));
        var vm = rig.Open();
        vm.StreamKey = Rig.Key;
        Rig.Wait(vm.PickScreenAsync());
        Rig.Wait(vm.ToggleSessionAsync());
        Assert.Contains(PlainMessages.Unexpected, vm.Status);
        Assert.Contains("Display went away", vm.ErrorDetail);
        Assert.True(vm.GoLive.CanExecute(null));
    });

    [Fact]
    public void ClosingSettings_ExplainsBadBitrateAndSavesAdvancedWhileLive() => Run(rig =>
    {
        var vm = rig.Open();
        vm.BitrateText = "abc";
        vm.OpenSettings.Execute(null);
        vm.CloseSettings.Execute(null);
        Assert.Contains("Settings were not saved. Bitrate", vm.Status);

        vm = rig.OpenReady();
        Rig.Wait(vm.ToggleSessionAsync());
        vm.OpenSettings.Execute(null);
        vm.IsAdvancedOpen = true;
        vm.CloseSettings.Execute(null);
        Assert.True(ConfigurationService.Load().AdvancedSettingsVisible);
        Assert.True(ConfigurationService.Load().FirstRunCompleted);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SuccessfulSave_ClearsTheEarlierSaveWarning(bool live) => Run(rig =>
    {
        var vm = rig.OpenReady();
        if (live) Rig.Wait(vm.ToggleSessionAsync());
        else vm.HideEverything.Execute(null);
        ConfigurationService.Save(new StreamPreferences());
        var path = ConfigurationService.ConfigFilePath;
        var good = File.ReadAllText(path);

        File.WriteAllText(path, "{ broken");
        vm.OpenSettings.Execute(null);
        vm.CloseSettings.Execute(null);
        Assert.Contains(PreferencesSession.SettingsSaveFailedNotice, vm.Status);

        File.WriteAllText(path, good);
        vm.OpenSettings.Execute(null);
        vm.CloseSettings.Execute(null);
        Assert.DoesNotContain(PreferencesSession.SettingsSaveFailedNotice, vm.Status);
        if (!live) Assert.StartsWith("Everything is hidden.", vm.Status);
    });

    [Fact]
    public void TypingABitrate_KeepsOneCustomChoice() => Run(rig =>
    {
        var vm = rig.Open();
        var presets = vm.Qualities.Count;
        vm.BitrateText = "1200";
        vm.BitrateText = "12000";
        Assert.Equal(presets + 1, vm.Qualities.Count);
        Assert.Equal(12000, vm.Quality!.Kbps);
    });
}
