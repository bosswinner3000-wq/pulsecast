using PulseCast.App.Capture;
using PulseCast.App.Capture.Wgc;
using PulseCast.App.Models;
using PulseCast.App.Validation;
using Windows.Graphics.Capture;

namespace PulseCast.App.Services;

internal sealed record SessionReadiness(bool CanStart, string StatusText);

internal sealed record HealthView(string Text, bool StepDownVisible, bool StepDownEnabled)
{
    public static readonly HealthView Clear = new(string.Empty, false, false);
}

/// <summary>What to show for a status. Null <see cref="Health"/> or <see cref="Activity"/> leaves it unchanged.</summary>
internal sealed record SessionStatusView(
    StreamStatus Status,
    string StatusText,
    string BadgeText,
    bool EditingEnabled,
    bool StopEnabled,
    HealthView? Health,
    string? Activity);

internal sealed record StepDownView(int BitrateKbps, string Explanation, string FooterText, HealthView Health);

internal sealed record LaneStatusView(string PrimaryText, string AlsoText, bool AlsoVisible);

internal readonly record struct StartSaveOptions(bool AdvancedVisible, bool SavePrimaryKey, bool SaveAlsoKey);

/// <summary>A picked screen or window, ready to become a capture session at start.</summary>
internal sealed record CaptureSourceChoice(int Width, int Height, Func<StreamConfig, AudioMixer, CaptureSession> Create)
{
    public static CaptureSourceChoice FromItem(GraphicsCaptureItem item) => new(
        item.Size.Width,
        item.Size.Height,
        (config, mixer) => CaptureSessionFactory.Create(item, config.MicrophoneDeviceId, config.LoopbackDeviceId, mixer))
    {
        Identity = item,
        CreateAudio = config => CaptureSessionFactory.CreateAudio(config.MicrophoneDeviceId, config.LoopbackDeviceId)
    };

    /// <summary>Choices with the same identity show the same screen.</summary>
    public object? Identity { get; init; }

    /// <summary>Sound devices for Go live when continuing a previewed session.</summary>
    public Func<StreamConfig, (IAudioCaptureSource? Microphone, IAudioCaptureSource? Loopback)>? CreateAudio { get; init; }
}

/// <summary>The screen a <see cref="StreamSessionController"/> drives. Called on the UI thread.</summary>
internal interface IStreamSessionView
{
    string ActivityText { get; set; }
    string CurrentStreamKey { get; }
    string CurrentAlsoStreamKey { get; }
    void ShowStatusText(string text);
    void SetStartEnabled(bool enabled);
    void SetStopEnabled(bool enabled);
    void SetEditingEnabled(bool enabled);
    void ShowStatus(SessionStatusView view);
    void RefreshReadiness();
}

/// <summary>
/// Start, stop, status, and health behavior for one session, independent of any UI toolkit.
/// Call it on the UI thread; continuations return to that thread.
/// </summary>
internal sealed partial class StreamSessionController
{
    internal const string PickSourceMessage = "Pick a display or window before starting Windows Capture.";
    internal const string AlreadyRunningMessage = "Stream is already starting or running.";
    internal const string PrivacyEndedMessage = "Stream ended. Everything is hidden.";
    internal const string PrivacyRecordingEndedMessage = "Recording ended. Everything is hidden.";

    /// <summary>Default chosen Jan 1, 2027: hiding everything also ends the stream. Set false to keep it running.</summary>
    internal static readonly bool EndStreamOnPrivacyOff = true;

    private readonly StreamService _service;
    private readonly PreferencesSession _preferences;
    private readonly IStreamSessionView _view;
    private readonly Func<bool> _captureSupported;
    private bool _privacyEnded;
    private bool _stopping;
    private string? _privacyStopError;
    private bool _recordOnly;

    public StreamSessionController(
        StreamService service,
        PreferencesSession preferences,
        IStreamSessionView view,
        Func<bool>? captureSupported = null)
    {
        _service = service;
        _preferences = preferences;
        _view = view;
        _captureSupported = captureSupported ?? WgcCapability.IsSupported;
    }

    public bool StartRequested { get; private set; }

    /// <summary>Whether Go live is currently offered.</summary>
    public bool CanStart { get; private set; } = true;

    /// <summary>Whether Stop is currently offered.</summary>
    public bool CanStop { get; private set; }

    /// <summary>Changes on every accepted start or stop, so older work can tell it was superseded.</summary>
    public int Generation { get; private set; }

    public Task StopInFlight { get; private set; } = Task.CompletedTask;

    public LoadWarningHolder LoadWarning { get; } = new();

    public bool IsActive => IsActiveStatus(_service.Status);

    /// <summary>
    /// True while a start is pending, any lane is busy, or a stop has not finished on the UI thread.
    /// The service reports Stopped before that, so no new start may begin in between.
    /// </summary>
    public bool IsBusy => StartRequested || IsActive || _service.Lanes.AnyBusy || _stopping;

    /// <summary>True while live, recording, starting, stopping, or saving a replay.</summary>
    public bool BlocksUpdate => IsBusy || !StopInFlight.IsCompleted || _service.Replay.IsSaving;

    /// <summary>Raised when the user stops a session that ran without failing or reconnecting.</summary>
    public event Action? CleanSessionCompleted;

    private volatile bool _sessionTroubled;
    private volatile bool _lanesStale;

    private void WatchForCleanSession()
    {
        _sessionTroubled = false;
        _lanesStale = _service.Lanes.Primary.Status == StreamStatus.Failed;
        _service.StatusChanged -= NoteTrouble;
        _service.StatusChanged += NoteTrouble;
        _service.Lanes.Changed -= NoteLaneTrouble;
        _service.Lanes.Changed += NoteLaneTrouble;
    }

    private void NoteTrouble(StreamStatus status)
    {
        if (status is StreamStatus.Failed or StreamStatus.Reconnecting) _sessionTroubled = true;
    }

    private void NoteLaneTrouble()
    {
        if (_lanesStale)
        {
            // A failure left from the previous session does not count against this one.
            if (_service.Lanes.Primary.Status == StreamStatus.Failed) return;
            _lanesStale = false;
        }

        NoteTrouble(_service.Lanes.Primary.Status);
        if (_service.Lanes.Also is { } also) NoteTrouble(also.Status);
    }

    public SessionReadiness CheckReadiness(StreamConfig config, bool hasCaptureSource)
    {
        var readiness = EvaluateReadiness(config, hasCaptureSource);
        CanStart = readiness.CanStart;
        return readiness;
    }

    private SessionReadiness EvaluateReadiness(StreamConfig config, bool hasCaptureSource)
    {
        if (!StreamConfigValidator.TryValidate(config, out var problem))
        {
            return new SessionReadiness(false, problem);
        }

        if (config.InputKind == CaptureInputKind.WindowsCapture)
        {
            if (!_captureSupported())
            {
                return new SessionReadiness(false, WgcCapability.Describe());
            }

            if (!hasCaptureSource)
            {
                return new SessionReadiness(false, PickSourceMessage);
            }
        }

        return new SessionReadiness(true,
            _service.Status == StreamStatus.Failed && !string.IsNullOrWhiteSpace(_service.LastFailure)
                ? DiagnosticRedactor.Redact(_service.LastFailure, config.StreamKey, config.AlsoStreamKey)
                : _privacyEnded ? PrivacyEndText : "Ready");
    }

    public async Task StartAsync(StreamConfig config, CaptureSourceChoice? source, StartSaveOptions saveOptions)
    {
        if (!StreamConfigValidator.TryValidate(config, out var problem))
        {
            _view.ShowStatusText(problem);
            SetCanStart(false);
            return;
        }

        if (IsBusy)
        {
            _view.ShowStatusText(AlreadyRunningMessage);
            return;
        }

        CaptureSession? captureSession = null;
        CaptureSession? previewed = null;
        if (config.InputKind == CaptureInputKind.WindowsCapture)
        {
            if (source is null)
            {
                _view.ShowStatusText(PickSourceMessage);
                return;
            }

            try
            {
                previewed = PreviewFor(source);
                captureSession = previewed ?? source.Create(config, _service.Mixer);
                config.CaptureWidth = Math.Max(1, source.Width);
                config.CaptureHeight = Math.Max(1, source.Height);
            }
            catch (Exception ex)
            {
                _view.ShowStatusText(DiagnosticRedactor.RedactException(ex, config.StreamKey, config.AlsoStreamKey));
                return;
            }
        }

        // Every accepted start lifts an earlier cover, including one set while idle.
        _privacyEnded = false;
        _privacyStopError = null;
        _service.ReleasePrivacyCover();

        _recordOnly = VerticalRecording.RecordsOnly(config.Destination, config.AlsoSendTo);
        if (CleanSessionCompleted is not null) WatchForCleanSession();
        StartRequested = true;
        var generation = ++Generation;
        _view.SetEditingEnabled(false);
        SetCanStart(false);
        SetCanStop(true);
        _view.ShowStatusText("Starting…");
        _view.ActivityText = "Launch requested (arguments redacted).";
        string? keyNotice = null;

        try
        {
            var saved = _preferences.SaveForStart(
                config, saveOptions.AdvancedVisible, saveOptions.SavePrimaryKey, saveOptions.SaveAlsoKey);
            keyNotice = saved.KeyNotice;
            if (saved.ActivityNotice is not null)
            {
                _view.ActivityText = saved.ActivityNotice;
            }

            if (previewed is not null)
            {
                // The service keeps owning a previewed session, also when this start is refused.
                captureSession = null;
                await ContinuePreviewAsync(config, source!, previewed).ConfigureAwait(true);
            }
            else
            {
                await _service.StartAsync(config, CancellationToken.None, captureSession, ownsCaptureSession: true)
                    .ConfigureAwait(true);
            }

            // Ownership transfers only while Starting/Running/Reconnecting; otherwise dispose locally.
            if (IsActive)
            {
                captureSession = null;
            }
        }
        catch (Exception ex)
        {
            if (generation != Generation) return;
            _view.ShowStatusText(DiagnosticRedactor.RedactException(ex, config.StreamKey, config.AlsoStreamKey));
            _view.ActivityText = "Start failed.";
            _view.SetEditingEnabled(true);
            SetCanStop(false);
            _view.RefreshReadiness();
        }
        finally
        {
            if (captureSession is not null)
            {
                try { await captureSession.DisposeAsync().ConfigureAwait(true); } catch { /* ignore */ }
            }

            StartRequested = false;
            if (!IsBusy) QueuePreviewSync();
        }

        if (generation != Generation)
        {
            // A stop that finished first could not refresh readiness while this start was pending.
            if (!IsBusy) _view.RefreshReadiness();
            return;
        }

        if (!string.IsNullOrWhiteSpace(_service.LaunchArgumentsRedacted))
        {
            var encoderNote = string.IsNullOrWhiteSpace(_service.LastEncoderSelectionExplanation)
                ? string.Empty
                : " · " + _service.LastEncoderSelectionExplanation;
            _view.ActivityText = "Launch args: " + _service.LaunchArgumentsRedacted + encoderNote;
        }

        _view.ShowStatus(DescribeStatus(_service.Status, config.StreamKey));
        if (IsActive && (previewed ?? _service.ActiveCapture)?.MissingAudioNotice is { } audioNotice)
        {
            keyNotice = keyNotice is null ? audioNotice : keyNotice + " " + audioNotice;
        }

        _view.ActivityText = PreferencesSession.KeepKeyNoticeVisible(keyNotice, _view.ActivityText);
    }

    /// <summary>Stops the session, or joins the stop already in progress.</summary>
    public Task StopAsync()
    {
        if (_stopping) return StopInFlight;
        _stopping = true;
        return StopInFlight = StopCoreAsync();
    }

    private async Task StopCoreAsync()
    {
        var generation = ++Generation;
        var clean = CleanSessionCompleted is not null && !_privacyEnded && !_sessionTroubled && _service.Status == StreamStatus.Running && !_service.EncoderExited
                    && (_service.Lanes.Also is null || _service.Lanes.Also.Status == StreamStatus.Running);
        SetCanStop(false);
        _view.ShowStatusText(_privacyEnded ? "Everything is hidden. Ending…" : "Stopping…");

        try
        {
            await _service.StopAsync().ConfigureAwait(true);
            if (clean && !_sessionTroubled && _service.Status == StreamStatus.Stopped) CleanSessionCompleted?.Invoke();
        }
        catch (Exception ex)
        {
            _stopping = false;
            if (generation != Generation) return;
            var error = DiagnosticRedactor.RedactException(
                ex, _view.CurrentStreamKey, _view.CurrentAlsoStreamKey);
            if (_privacyEnded) _privacyStopError = error;
            _view.ShowStatusText(error);
        }

        _stopping = false;
        if (generation != Generation) return;
        _view.ShowStatus(DescribeStatus(StreamStatus.Stopped, _view.CurrentStreamKey));
        if (!IsBusy) QueuePreviewSync();
    }

    /// <summary>Describes a status and records whether Stop is offered.</summary>
    public SessionStatusView DescribeStatus(StreamStatus status, string? streamKey)
    {
        var failure = DiagnosticRedactor.Redact(_service.LastFailure, streamKey, _view.CurrentAlsoStreamKey);
        var text = status switch
        {
            StreamStatus.Starting => "Starting…",
            StreamStatus.Running => "Running"
                + (string.IsNullOrWhiteSpace(_service.LastCaptureBridgeSummary)
                    ? string.Empty
                    : " · " + _service.LastCaptureBridgeSummary) + ".",
            StreamStatus.Failed => string.IsNullOrWhiteSpace(failure) ? "Failed" : $"Failed: {failure}",
            StreamStatus.Reconnecting => "Reconnecting…",
            _ => _privacyEnded ? PrivacyEndText : "Stopped"
        };
        var badge = status switch
        {
            StreamStatus.Starting => "Starting",
            StreamStatus.Running => "Live",
            StreamStatus.Failed => "Failed",
            StreamStatus.Reconnecting => "Reconnecting",
            _ => "Ready"
        };

        // Either lane keeps the session busy, so one failed lane never unlocks editing.
        var lanes = _service.Lanes;
        var busy = IsActiveStatus(status) || lanes.AnyBusy;
        var stopEnabled = busy || status == StreamStatus.Failed
                          || lanes.Primary.Status == StreamStatus.Failed
                          || lanes.Also?.Status == StreamStatus.Failed;

        HealthView? health = null;
        string? activity = null;
        if (status is StreamStatus.Stopped or StreamStatus.Failed or StreamStatus.Starting)
        {
            if (status is StreamStatus.Stopped or StreamStatus.Failed)
            {
                var summary = _service.LastPostStreamSummary;
                if (!string.IsNullOrWhiteSpace(summary) &&
                    !summary.StartsWith("No overload", StringComparison.OrdinalIgnoreCase))
                {
                    activity = summary;
                }
            }

            // Stopped and Failed must drop the live overload line. Leaving it up made a
            // finished session look still overloaded. Starting clears the previous session too.
            health = HealthView.Clear;
        }
        else if (status == StreamStatus.Running && _service.LastHealthWarning is { } warning)
        {
            health = new HealthView(DescribeWarning(warning), true, true);
        }

        CanStop = stopEnabled;
        return new SessionStatusView(status, text, badge, !busy, stopEnabled, health, activity);
    }

    /// <summary>Shows or clears a warning. This never changes quality.</summary>
    public HealthView DescribeHealth(StreamHealthWarning? warning) =>
        warning is null
            ? HealthView.Clear
            : new HealthView(DescribeWarning(warning), true, _service.Status == StreamStatus.Running);

    /// <summary>Lowers quality one step. Call only from an explicit user action.</summary>
    public StepDownView ApplyStepDown(int currentBitrateKbps)
    {
        var result = _service.ApplyVideoQualityStepDown(currentBitrateKbps);
        var bitrate = Math.Clamp(
            result.NewBitrateKbps,
            StreamConfigValidator.MinBitrateKbps,
            StreamConfigValidator.MaxBitrateKbps);
        return new StepDownView(
            bitrate,
            result.Explanation,
            result.FooterText,
            new HealthView(result.Explanation, result.Decreased, false));
    }

    public string? CurrentLoadWarning()
    {
        if (!string.IsNullOrWhiteSpace(LoadWarning.PlainText))
        {
            return LoadWarning.PlainText;
        }

        var warning = _service.ActiveHealthWarning;
        return warning is null ? null : DescribeWarning(warning);
    }

    public LaneStatusView DescribeLanes(string? alsoSendTo)
    {
        var primary = _service.Lanes.Primary.StatusLine();
        if (_service.Lanes.Also is { } also)
        {
            return new LaneStatusView(primary, also.StatusLine(), true);
        }

        return DualOutput.IsEnabled(alsoSendTo)
            ? new LaneStatusView(primary, $"{alsoSendTo} (Vertical): Stopped", true)
            : new LaneStatusView(primary, "Also send to (Vertical): Off", false);
    }

    private string PrivacyEndText => _privacyStopError is not null
        ? "Everything is hidden, but stopping failed: " + _privacyStopError
        : _recordOnly ? PrivacyRecordingEndedMessage : PrivacyEndedMessage;

    /// <summary>
    /// Covers output and flushes capture and replay, then ends any running session through the
    /// normal stop, which also finishes a recording. <see cref="StopInFlight"/> tracks that stop.
    /// Returns the notice to show.
    /// </summary>
    public string TurnPrivacyOff()
    {
        _hides++;
        if (EndStreamOnPrivacyOff && IsBusy)
        {
            _privacyEnded = true;
            _privacyStopError = null;
            _service.PrivacyOffForStop();
            var summary = _service.LastCaptureBridgeSummary;
            _ = StopAsync();

            return "Privacy off — everything is hidden and replay is cleared."
                + (string.IsNullOrWhiteSpace(summary) ? string.Empty : " " + summary);
        }

        _service.PrivacyOff();
        return "Privacy off — capture queues flushed; preview cleared."
            + (string.IsNullOrWhiteSpace(_service.LastCaptureBridgeSummary)
                ? string.Empty
                : " " + _service.LastCaptureBridgeSummary);
    }

    private void SetCanStart(bool enabled)
    {
        CanStart = enabled;
        _view.SetStartEnabled(enabled);
    }

    private void SetCanStop(bool enabled)
    {
        CanStop = enabled;
        _view.SetStopEnabled(enabled);
    }

    private static string DescribeWarning(StreamHealthWarning warning) =>
        warning.PlainStatus + " Next: " + warning.SuggestedAction + ".";

    private static bool IsActiveStatus(StreamStatus status) =>
        status is StreamStatus.Starting or StreamStatus.Running or StreamStatus.Reconnecting;
}
