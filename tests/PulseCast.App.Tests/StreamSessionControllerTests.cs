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
        public void RefreshReadiness() { }
    }
}
