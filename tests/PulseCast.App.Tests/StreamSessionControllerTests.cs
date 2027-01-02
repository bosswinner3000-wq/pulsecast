using System.Diagnostics;
using PulseCast.App.Capture;
using PulseCast.App.Models;
using PulseCast.App.Services;
using PulseCast.App.Tests.Fakes;
using Xunit;

namespace PulseCast.App.Tests;

[Collection("PulseCastConfigFile")]
public class StreamSessionControllerTests : IAsyncLifetime
{
    private static readonly StreamHealthWarning Warning =
        new(StreamHealthKind.EncoderOverload, "Encoder is overloaded.", "Lower video quality");

    private readonly string _dir;
    private readonly StreamService _service;
    private readonly FakeView _view = new();
    private readonly StreamSessionController _session;

    public StreamSessionControllerTests()
    {
        Clean();
        _service = MockHardwareHarness.CreateIdleService(MockHardwareHarness.CreateStubFfmpeg(out _dir));
        _session = new StreamSessionController(_service, new PreferencesSession(), _view, () => true);
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await MockHardwareHarness.DisposeQuietly(_service, dir: _dir);
        Clean();
    }

    [Fact]
    public void Readiness_RequiresValidConfigAndCaptureSource()
    {
        Assert.Equal(new SessionReadiness(true, "Ready"), _session.CheckReadiness(Config(), false));

        var invalid = Config();
        invalid.BitrateKbps = 1;
        Assert.False(_session.CheckReadiness(invalid, false).CanStart);

        var capture = MockHardwareHarness.CaptureConfig(64, 64);
        Assert.Equal(
            new SessionReadiness(false, StreamSessionController.PickSourceMessage),
            _session.CheckReadiness(capture, false));
        Assert.True(_session.CheckReadiness(capture, true).CanStart);

        var unsupported = new StreamSessionController(_service, new PreferencesSession(), _view, () => false);
        Assert.False(unsupported.CheckReadiness(capture, true).CanStart);
    }

    [Fact]
    public async Task StartAndStop_DriveTheView_AndSavePreferences()
    {
        await _session.StartAsync(Config(), null, new StartSaveOptions(true, false, false));

        Assert.True(_session.IsActive);
        Assert.False(_session.StartRequested);
        Assert.False(_view.StartEnabled);
        Assert.StartsWith("Launch args:", _view.ActivityText);
        Assert.DoesNotContain(MockHardwareHarness.SecretStreamKey, _view.ActivityText);
        Assert.Equal("Live", _view.Status!.BadgeText);
        Assert.False(_view.Status.EditingEnabled);
        Assert.True(_view.Status.StopEnabled);
        Assert.True(ConfigurationService.Load().AdvancedSettingsVisible);

        var generation = _session.Generation;
        await _session.StartAsync(Config(), null, default);
        Assert.Equal(StreamSessionController.AlreadyRunningMessage, _view.Text);
        Assert.Equal(generation, _session.Generation);

        await _session.StopAsync();
        Assert.True(_session.StopInFlight.IsCompleted);
        Assert.Equal(StreamStatus.Stopped, _view.Status.Status);
        Assert.True(_view.Status.EditingEnabled);
        Assert.Equal(HealthView.Clear, _view.Status.Health);
    }

    [Fact]
    public async Task Start_RejectsMissingOrFailingCaptureSource()
    {
        var config = MockHardwareHarness.CaptureConfig(64, 64);
        await _session.StartAsync(config, null, default);
        Assert.Equal(StreamSessionController.PickSourceMessage, _view.Text);

        var failing = new CaptureSourceChoice(64, 64, (_, _) =>
            throw new InvalidOperationException("bad " + MockHardwareHarness.SecretStreamKey));
        await _session.StartAsync(config, failing, default);
        Assert.DoesNotContain(MockHardwareHarness.SecretStreamKey, _view.Text);
        Assert.False(_session.IsBusy);
    }

    [Fact]
    public async Task StartFailure_ReenablesEditing()
    {
        await _service.DisposeAsync();
        await _session.StartAsync(Config(), null, default);

        Assert.Equal("Start failed.", _view.ActivityText);
        Assert.True(_view.EditingEnabled);
        Assert.False(_view.StopEnabled);
        Assert.False(_session.StartRequested);
    }

    [Fact]
    public async Task Warning_OffersStepDown_WithoutChangingQuality()
    {
        Assert.False(_session.DescribeHealth(Warning).StepDownEnabled);
        var config = Config();
        config.BitrateKbps = 6000;
        await _session.StartAsync(config, null, default);

        Assert.Equal(
            new HealthView("Encoder is overloaded. Next: Lower video quality.", true, true),
            _session.DescribeHealth(Warning));
        Assert.Equal(HealthView.Clear, _session.DescribeHealth(null));
        Assert.Equal(6000, config.BitrateKbps);
        Assert.Equal(6000, ConfigurationService.Load().BitrateKbps);

        var step = _session.ApplyStepDown(6000);
        Assert.Equal(4500, step.BitrateKbps);
        Assert.Equal(StepDownResult.AppliedFooter, step.FooterText);
        Assert.False(step.Health.StepDownEnabled);
    }

    [Fact]
    public void StepDown_StopsAt500KbpsFloor()
    {
        Assert.Equal(500, _session.ApplyStepDown(600).BitrateKbps);
        var floor = _session.ApplyStepDown(500);
        Assert.Equal(500, floor.BitrateKbps);
        Assert.False(floor.Health.StepDownVisible);
        Assert.Equal(floor.Explanation, floor.FooterText);
    }

    [Fact]
    public void LoadWarning_PrefersExplicitText()
    {
        Assert.Null(_session.CurrentLoadWarning());
        _session.LoadWarning.PlainText = "Busy";
        Assert.Equal("Busy", _session.CurrentLoadWarning());
    }

    [Fact]
    public void OneFailedLane_KeepsSessionBusyWhileTheOtherRuns()
    {
        Assert.False(_session.DescribeLanes(DualOutput.Off).AlsoVisible);
        Assert.Equal("YouTube (Vertical): Stopped", _session.DescribeLanes(OutputDestination.YouTube).AlsoText);

        _service.Lanes.EnableAlso(OutputDestination.YouTube);
        _service.Lanes.Primary.SetFailed("primary failed");
        _service.Lanes.Also!.SetStatus(StreamStatus.Running);

        Assert.True(_session.IsBusy);
        var view = _session.DescribeStatus(StreamStatus.Failed, null);
        Assert.False(view.EditingEnabled);
        Assert.True(view.StopEnabled);
        Assert.Equal(_service.Lanes.Also.StatusLine(), _session.DescribeLanes(null).AlsoText);

        _service.Lanes.Also.SetStatus(StreamStatus.Stopped);
        view = _session.DescribeStatus(StreamStatus.Stopped, null);
        Assert.True(view.EditingEnabled);
        Assert.True(view.StopEnabled);
    }

    [Fact]
    public void PrivacyOff_CoversEveryOutput()
    {
        Assert.StartsWith("Privacy off", _session.TurnPrivacyOff());
        Assert.True(_service.Preview.IsPrivacyCoverVisible);
        Assert.True(_service.VerticalPreview.IsPrivacyCoverVisible);
        Assert.True(_service.Studio.IsPrivacyCoverVisible);
        Assert.Null(_view.Status);
        Assert.Equal("Ready", _session.CheckReadiness(Config(), false).StatusText);
    }

    [Fact(Timeout = 20000)]
    public async Task PrivacyOff_WhileLive_HidesFirst_ThenEndsStream()
    {
        await _session.StartAsync(Config(), null, default);
        _service.Replay.Enable(10);
        _service.Replay.AdmitSyntheticSeconds(4);
        var coveredBeforeStop = false;
        _service.StatusChanged += status =>
        {
            if (status == StreamStatus.Stopped)
            {
                coveredBeforeStop = _service.Preview.IsPrivacyCoverVisible && _service.Replay.BufferedSeconds == 0;
            }
        };

        var notice = _session.TurnPrivacyOff();
        Assert.StartsWith("Privacy off", notice);
        Assert.True(_service.Preview.IsPrivacyCoverVisible);
        Assert.Equal(0, _service.Replay.BufferedSeconds);

        await _session.StopInFlight;
        Assert.True(coveredBeforeStop);
        Assert.Equal(StreamStatus.Stopped, _service.Status);
        Assert.False(_session.IsBusy);
        Assert.Equal(StreamSessionController.PrivacyEndedMessage, _view.Status!.StatusText);
        Assert.Contains("Stream ended", _view.Status.StatusText);
        Assert.True(_view.Status.EditingEnabled);
        // The window refreshes readiness after Stopped, which must keep the message.
        Assert.Equal(
            new SessionReadiness(true, StreamSessionController.PrivacyEndedMessage),
            _session.CheckReadiness(Config(), false));
        Assert.True(_service.Preview.IsPrivacyCoverVisible);
        Assert.True(_service.VerticalPreview.IsPrivacyCoverVisible);
        Assert.True(_service.Studio.IsPrivacyCoverVisible);

        _session.TurnPrivacyOff();
        Assert.Equal(StreamSessionController.PrivacyEndedMessage, _session.CheckReadiness(Config(), false).StatusText);

        await _session.StartAsync(Config(), null, default);
        Assert.True(_session.IsActive);
        Assert.False(_service.Preview.IsPrivacyCoverVisible);
        Assert.False(_service.VerticalPreview.IsPrivacyCoverVisible);
        Assert.False(_service.Studio.IsPrivacyCoverVisible);
        await _session.StopAsync();
        Assert.Equal("Stopped", _view.Status.StatusText);
        Assert.Equal("Ready", _session.CheckReadiness(Config(), false).StatusText);
    }

    [Fact(Timeout = 20000)]
    public async Task PrivacyOff_WhileRecording_QuitsEncoderGracefully()
    {
        var recording = Path.Combine(_dir, "copy.mp4");
        var stub = Path.Combine(_dir, "ffmpeg.exe");
        var service = new StreamService(_ => new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c \"pause > nul & echo finished> \"{recording}\"\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true
            }
        })
        {
            FfmpegPath = stub,
            GracefulQuitDeadline = TimeSpan.FromSeconds(10)
        };
        try
        {
            var session = new StreamSessionController(service, new PreferencesSession(), _view, () => true);
            var config = Config();
            config.RecordLocally = true;
            config.LocalRecordingPath = recording;
            await session.StartAsync(config, null, default);
            Assert.True(session.IsActive);
            Assert.False(File.Exists(recording));

            session.TurnPrivacyOff();
            await session.StopInFlight;

            Assert.True(File.Exists(recording), "The encoder was not asked to quit gracefully.");
            Assert.Equal(StreamSessionController.PrivacyEndedMessage, _view.Status!.StatusText);
        }
        finally
        {
            await MockHardwareHarness.DisposeQuietly(service);
        }
    }

    [Fact(Timeout = 20000)]
    public async Task PrivacyOff_WhileCapturing_KeepsCoverAfterTeardown()
    {
        var clients = new List<Stream>();
        var service = MockHardwareHarness.CreateIdleService(Path.Combine(_dir, "ffmpeg.exe"), pipeClients: clients);
        try
        {
            var session = new StreamSessionController(service, new PreferencesSession(), _view, () => true);
            CaptureSession? capture = null;
            var source = new CaptureSourceChoice(8, 8, (_, _) =>
                capture = new CaptureSession(new FakeVideoCaptureSource(8, 8, 1, 2, 3), null, null));
            await session.StartAsync(MockHardwareHarness.CaptureConfig(8, 8), source, default);
            Assert.True(session.IsActive);

            session.TurnPrivacyOff();
            Assert.True(capture!.Privacy.IsPrivacyOff);
            await session.StopInFlight;

            Assert.Equal(StreamStatus.Stopped, service.Status);
            Assert.True(service.Preview.IsPrivacyCoverVisible);
            Assert.True(service.VerticalPreview.IsPrivacyCoverVisible);
            Assert.Equal(StreamSessionController.PrivacyEndedMessage, _view.Status!.StatusText);
        }
        finally
        {
            await MockHardwareHarness.DisposeQuietly(service, clients: clients);
        }
    }

    [Fact(Timeout = 20000)]
    public async Task PrivacyOff_DuringStartup_NeverLaunchesEncoder()
    {
        var launches = 0;
        var probe = new HeldProbe();
        var service = new StreamService(_ =>
        {
            Interlocked.Increment(ref launches);
            return MockHardwareHarness.CreateIdleProcess();
        })
        {
            FfmpegPath = Path.Combine(_dir, "ffmpeg.exe"),
            EncoderProbe = new FfmpegProbe(probe)
        };
        try
        {
            var session = new StreamSessionController(service, new PreferencesSession(), _view, () => true);
            var source = new CaptureSourceChoice(8, 8, (_, _) =>
                new CaptureSession(new FakeVideoCaptureSource(8, 8, 1, 2, 3), null, null));
            var config = MockHardwareHarness.CaptureConfig(8, 8);
            config.ResolvedFfmpegEncoder = null;
            var start = session.StartAsync(config, source, default);
            await probe.Entered.Task;

            session.TurnPrivacyOff();
            probe.Release.TrySetResult();
            await session.StopInFlight;
            await start;
            Assert.False(session.IsBusy);
            Assert.Equal(1, _view.Refreshes);

            Assert.Equal(0, launches);
            Assert.Equal(StreamStatus.Stopped, service.Status);
            Assert.True(service.Preview.IsPrivacyCoverVisible);
            Assert.Equal(StreamSessionController.PrivacyEndedMessage, _view.Status!.StatusText);
        }
        finally
        {
            probe.Release.TrySetResult();
            await MockHardwareHarness.DisposeQuietly(service);
        }
    }

    [Theory(Timeout = 20000)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Start_IsRefused_UntilStopFinishesOnTheUiThread(bool privacy)
    {
        await _session.StartAsync(Config(), null, default);
        var ui = new HeldContext();
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(ui);
        try
        {
            if (privacy) _session.TurnPrivacyOff();
            else _ = _session.StopAsync();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }

        // The service has stopped, but the controller has not finished stopping on the UI thread.
        await ui.Posted.Task;
        Assert.Equal(StreamStatus.Stopped, _service.Status);
        Assert.True(_session.IsBusy);
        var generation = _session.Generation;
        await _session.StartAsync(Config(), null, default);
        Assert.Same(_session.StopInFlight, _session.StopAsync());
        Assert.Equal(generation, _session.Generation);
        Assert.Equal(StreamStatus.Stopped, _service.Status);
        Assert.Equal(privacy, _service.Preview.IsPrivacyCoverVisible);

        ui.RunAll();
        await _session.StopInFlight;
        Assert.False(_session.IsBusy);
        Assert.Equal(StreamStatus.Stopped, _view.Status!.Status);

        await _session.StartAsync(Config(), null, default);
        Assert.True(_session.IsActive);
        Assert.Equal(StreamStatus.Running, _view.Status.Status);
    }

    private sealed class HeldContext : SynchronizationContext
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<Action> _work = new();
        public TaskCompletionSource Posted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override void Post(SendOrPostCallback d, object? state)
        {
            _work.Enqueue(() => d(state));
            Posted.TrySetResult();
        }

        public void RunAll()
        {
            while (_work.TryDequeue(out var work)) work();
        }
    }

    [Theory(Timeout = 20000)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PrivacyOff_DuringLaunch_CancelsWithoutFallback(bool failLaunch)
    {
        var launches = 0;
        var launching = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        StreamSessionController? session = null;
        var service = new StreamService(_ =>
        {
            Interlocked.Increment(ref launches);
            launching.TrySetResult();
            if (failLaunch)
            {
                session!.TurnPrivacyOff();
                throw new InvalidOperationException("simulated NVENC init failure");
            }

            return MockHardwareHarness.CreateIdleProcess();
        })
        {
            FfmpegPath = Path.Combine(_dir, "ffmpeg.exe"),
            AllowEncoderFallback = true,
            GracefulQuitDeadline = TimeSpan.FromMilliseconds(200)
        };
        try
        {
            session = new StreamSessionController(service, new PreferencesSession(), _view, () => true);
            var source = new CaptureSourceChoice(8, 8, (_, _) =>
                new CaptureSession(new FakeVideoCaptureSource(8, 8, 1, 2, 3), null, null));
            var config = MockHardwareHarness.CaptureConfig(8, 8);
            config.ResolvedFfmpegEncoder = "h264_nvenc";
            var start = session.StartAsync(config, source, default);
            await launching.Task;
            if (!failLaunch) session.TurnPrivacyOff();

            // Well under the 15 second pipe-connect wait.
            await start.WaitAsync(TimeSpan.FromSeconds(8));
            await session.StopInFlight;

            Assert.Equal(1, launches);
            Assert.Equal(StreamStatus.Stopped, service.Status);
            Assert.True(service.Preview.IsPrivacyCoverVisible);
            Assert.Equal(StreamSessionController.PrivacyEndedMessage, _view.Status!.StatusText);
        }
        finally
        {
            await MockHardwareHarness.DisposeQuietly(service);
        }
    }

    [Theory(Timeout = 20000)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FailedSecondLaneLaunch_KeepsStreamKeyMasked(bool privacy)
    {
        var launches = 0;
        StreamSessionController? session = null;
        var service = new StreamService(_ =>
        {
            if (Interlocked.Increment(ref launches) > 1)
            {
                if (!privacy) throw new InvalidOperationException("second lane failed");
                session!.TurnPrivacyOff();
                throw new OperationCanceledException();
            }

            return new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = $"/c \"echo oops {MockHardwareHarness.SecretStreamKey} 1>&2 & pause > nul\"",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                }
            };
        })
        {
            FfmpegPath = Path.Combine(_dir, "ffmpeg.exe")
        };
        try
        {
            session = new StreamSessionController(service, new PreferencesSession(), _view, () => true);
            var config = Config();
            config.Destination = OutputDestination.LocalTest;
            config.AlsoSendTo = OutputDestination.YouTube;
            config.AlsoServerUrl = "rtmps://a.rtmps.youtube.com/live2";
            config.AlsoStreamKey = "also-dummy-key";

            await session.StartAsync(config, null, default);
            await session.StopAsync();

            Assert.Equal(2, launches);
            Assert.Contains("oops", service.LastStderrRedacted);
            Assert.DoesNotContain(MockHardwareHarness.SecretStreamKey, service.LastStderrRedacted);
        }
        finally
        {
            await MockHardwareHarness.DisposeQuietly(service);
        }
    }

    internal sealed class HeldProbe : IProcessOutputRunner
    {
        private readonly FakeFfmpegProbeRunner _inner = new(["libx264"]);
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<ProcessOutputResult> RunAsync(
            string fileName, IReadOnlyList<string> arguments, TimeSpan timeout, CancellationToken cancellationToken = default)
        {
            Entered.TrySetResult();
            await Release.Task;
            return await _inner.RunAsync(fileName, arguments, timeout, cancellationToken);
        }
    }

    private static StreamConfig Config() => MockHardwareHarness.SyntheticConfig(EncoderLabels.Windows, "h264_mf");

    private static void Clean()
    {
        StreamKeyStore.ResetForTests();
        File.Delete(ConfigurationService.ConfigFilePath);
    }

    private sealed class FakeView : IStreamSessionView
    {
        public string ActivityText { get; set; } = string.Empty;
        public string CurrentStreamKey => MockHardwareHarness.SecretStreamKey;
        public string CurrentAlsoStreamKey => string.Empty;
        public string Text { get; private set; } = string.Empty;
        public bool StartEnabled { get; private set; } = true;
        public bool StopEnabled { get; private set; }
        public bool EditingEnabled { get; private set; } = true;
        public SessionStatusView? Status { get; private set; }

        public void ShowStatusText(string text) => Text = text;
        public void SetStartEnabled(bool enabled) => StartEnabled = enabled;
        public void SetStopEnabled(bool enabled) => StopEnabled = enabled;
        public void SetEditingEnabled(bool enabled) => EditingEnabled = enabled;
        public void ShowStatus(SessionStatusView view) => Status = view;
        public int Refreshes { get; private set; }
        public void RefreshReadiness() => Refreshes++;
    }
}
