using System.Diagnostics;
using System.Text;
using PulseCast.App.Capture;
using PulseCast.App.Capture.Camera;
using PulseCast.App.Models;
using PulseCast.App.Validation;

namespace PulseCast.App.Services;

public sealed partial class StreamService : IAsyncDisposable
{
    /// <summary>Default time to wait for graceful 'q' before forced tree-kill.</summary>
    public static readonly TimeSpan DefaultGracefulQuitDeadline = TimeSpan.FromSeconds(5);

    /// <summary>Default time to wait after Kill(entireProcessTree) before giving up on WaitForExit.</summary>
    public static readonly TimeSpan DefaultForcedExitDeadline = TimeSpan.FromSeconds(5);

    /// <summary>Default time budget for final stdout/stderr drain after the child exits.</summary>
    public static readonly TimeSpan DefaultDrainDeadline = TimeSpan.FromSeconds(2);

    /// <summary>Bounded capture for stderr diagnostics (characters).</summary>
    public const int MaxStderrCaptureChars = 32_768;

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Func<ProcessStartInfo, Process> _processFactory;
    private readonly FfmpegProgressParser _progressParser = new();
    private StreamHealthMonitor _healthMonitor = new();
    private Process? _process;
    private Process? _alsoProcess;
    private CancellationTokenSource? _sessionCts;
    private Task? _stdoutDrainTask;
    private Task? _stderrDrainTask;
    private Task? _alsoStdoutDrainTask;
    private Task? _alsoStderrDrainTask;

    internal Task?[] DrainTasks => [_stdoutDrainTask, _stderrDrainTask, _alsoStdoutDrainTask, _alsoStderrDrainTask];
    private string? _sessionStreamKey;
    private string? _alsoStreamKey;
    private int _generation;
    private bool _startInFlight;
    private bool _disposed;
    private readonly StringBuilder _stderrCapture = new();
    private readonly object _stderrGate = new();
    private CaptureSession? _captureSession;
    private CapturePipeBridge? _captureBridge;
    private CameraLayerCapturePump? _cameraPump;
    private bool _ownsCaptureSession;
    private readonly ICameraCaptureSourceFactory _cameraFactory;
    private StreamConfig? _activeConfig;
    private StreamConfig? _alsoConfig;
    private string? _resolvedFfmpegPath;
    private int _rtmpRetryCount;
    private int _alsoRtmpRetryCount;
    private FfmpegProbeResult? _cachedEncoderProbe;
    private string? _cachedEncoderProbePath;

    /// <summary>Shared latest composed frame for the large honest preview (Milestone 2.1).</summary>
    public PreviewFrameSlot Preview { get; } = new();

    /// <summary>Short overlay graph for Milestone 2.2+ (camera / image / text / card).</summary>
    public PreviewLayerGraph Layers { get; } = new();

    /// <summary>UVC webcam / capture card / virtual cam hub (Milestone 3.2).</summary>
    public CameraDeviceHub Cameras { get; }

    public LayoutSession Layouts { get; }

    /// <summary>Pumps bound camera / capture-card frames onto preview layers during a session.</summary>
    public CameraLayerCapturePump CameraFrames { get; }

    /// <summary>Browser phone camera over local HTTPS. Off until started.</summary>
    internal PulseCast.App.Capture.Phone.PhoneCameraHost PhoneCamera { get; set; }

    /// <summary>Portrait second canvas (Milestone 2.3) — own crop/layout; not Studio Mode.</summary>
    public VerticalCanvas Vertical { get; } = new();

    /// <summary>Latest portrait frame when Vertical is enabled.</summary>
    public PreviewFrameSlot VerticalPreview { get; } = new();

    /// <summary>Milestone 4.1 slim audio mixer (mic + desktop).</summary>
    public AudioMixer Mixer { get; } = new();

    /// <summary>Milestone 5.2 per-destination status (primary + optional Also send to).</summary>
    public DestinationLaneSet Lanes { get; } = new();

    /// <summary>Milestone 5.3 replay buffer — off until enabled.</summary>
    public ReplayBuffer Replay { get; } = new();

    /// <summary>Milestone 5.3 virtual camera output — off until enabled.</summary>
    public VirtualCameraOutput VirtualCamera { get; } = new();

    /// <summary>Milestone 5.3 optional studio mode — not the default window.</summary>
    public StudioMode Studio { get; } = new();

    public StreamService()
        : this(info => new Process { StartInfo = info, EnableRaisingEvents = true })
    {
    }

    public StreamService(Func<ProcessStartInfo, Process> processFactory)
        : this(processFactory, CameraDeviceServices.CreateDefaultHub())
    {
    }

    public StreamService(Func<ProcessStartInfo, Process> processFactory, CameraDeviceHub cameras)
        : this(processFactory, cameras, CameraDeviceServices.CreateDefaultCaptureFactory())
    {
    }

    public StreamService(
        Func<ProcessStartInfo, Process> processFactory,
        CameraDeviceHub cameras,
        ICameraCaptureSourceFactory cameraFactory)
    {
        _processFactory = processFactory ?? throw new ArgumentNullException(nameof(processFactory));
        Cameras = cameras ?? throw new ArgumentNullException(nameof(cameras));
        _cameraFactory = cameraFactory ?? throw new ArgumentNullException(nameof(cameraFactory));
        Layouts = new LayoutSession(Layers, Cameras);
        Vertical.FollowLayouts(Layouts);
        Replay.StreamEncoder = () => LastEncoderSelection?.FfmpegId;
        Studio.Fade = Layers.Fade;
        var phoneFeed = new PulseCast.App.Capture.Phone.PhoneCameraFeed { IsMicrophoneMuted = () => Mixer.Phone.IsMuted };
        PhoneCamera = new PulseCast.App.Capture.Phone.PhoneCameraHost(phoneFeed, Cameras);
        CameraFrames = new CameraLayerCapturePump(
            Layers, Cameras, new PulseCast.App.Capture.Phone.PhoneCameraSourceFactory(_cameraFactory, phoneFeed));
        Lanes.Changed += () => ReportRecorder?.ObserveLanes(Lanes.Primary.Status, Lanes.Also?.Status ?? StreamStatus.Stopped);
        _progressParser.ProgressUpdated += snapshot =>
        {
            LastProgress = snapshot;
            if (snapshot.Frame > 0) _primaryDelivered = true;
            ReportRecorder?.Observe(snapshot);
            ProgressChanged?.Invoke(snapshot);
            var update = _healthMonitor.Observe(snapshot);
            if (!update.Changed)
            {
                return;
            }

            PublishPrimaryHealth(update.Warning);
        };
    }

    /// <summary>Time to wait for graceful 'q' before forced tree-kill.</summary>
    public TimeSpan GracefulQuitDeadline { get; set; } = DefaultGracefulQuitDeadline;

    /// <summary>Time to wait after Kill(entireProcessTree) before giving up on WaitForExit.</summary>
    public TimeSpan ForcedExitDeadline { get; set; } = DefaultForcedExitDeadline;

    /// <summary>Time budget for final stdout/stderr drain after the child exits.</summary>
    public TimeSpan DrainDeadline { get; set; } = DefaultDrainDeadline;

    /// <summary>
    /// When true (default), attempt automatic republish after a transient RTMP disconnect
    /// (Winsock abort/reset/refused, or no answer while recovering). Stop still cancels immediately.
    /// </summary>
    public bool AutoRepublishOnRtmpDisconnect { get; set; } = true;

    /// <summary>Max automatic republish attempts for one outage.</summary>
    public int MaxRtmpRepublishAttempts { get; set; } = RepublishRetry.DefaultMaxAttempts;

    /// <summary>Delay before the first republish attempt. Later attempts wait up to five times as long.</summary>
    public TimeSpan RepublishBackoff { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>Explainable Auto/manual encoder selection from the last Start (1.4 policy on 1.5 path).</summary>
    public string? LastEncoderSelectionExplanation { get; private set; }

    /// <summary>Last full encoder selection (capabilities + fallback explanation).</summary>
    public EncoderSelectionResult? LastEncoderSelection { get; private set; }

    /// <summary>When false, unavailable manual HW encoders fail instead of falling back to Windows.</summary>
    public bool AllowEncoderFallback { get; set; } = true;

    /// <summary>Latest plain-words overload / drop warning while live (1.6).</summary>
    public StreamHealthWarning? LastHealthWarning { get; private set; }

    /// <summary>Post-stream health summary (keys/destinations never included).</summary>
    public string LastPostStreamSummary { get; private set; } = string.Empty;

    public string FfmpegPath { get; set; } = "ffmpeg";

    /// <summary>
    /// Test seam. When null, Start uses a real <see cref="FfmpegProbe"/> and caches a successful
    /// runtime probe so the next Start does not repeat the hardware encode probes.
    /// </summary>
    public FfmpegProbe? EncoderProbe { get; set; }

    public string LaunchArgumentsRedacted { get; private set; } = string.Empty;

    private string _primaryLaunchArgumentsRedacted = string.Empty;
    private string _alsoLaunchArgumentsRedacted = string.Empty;

    public string? LastFailure { get; private set; }

    public FfmpegProgressSnapshot? LastProgress { get; private set; }

    /// <summary>Redacted stderr tail captured during the current/last session.</summary>
    public string LastStderrRedacted { get; private set; } = string.Empty;

    /// <summary>Redacted also-send-to publisher stderr. Secrets are masked before this is stored.</summary>
    public string LastAlsoStderrRedacted { get; private set; } = string.Empty;

    public StreamStatus Status { get; private set; } = StreamStatus.Stopped;

    public int Generation => Volatile.Read(ref _generation);

    /// <summary>Last capture bridge copy accounting summary when WindowsCapture was used.</summary>
    public string? LastCaptureBridgeSummary { get; private set; }

    /// <summary>Path of the last pipeline telemetry JSON written on stop (Dev P95/drop evidence).</summary>
    public string? LastTelemetryReportPath { get; private set; }

    public event Action<StreamStatus>? StatusChanged;

    /// <summary>Set by the app host. Null keeps tests and tools from writing reports.</summary>
    internal SessionReportRecorder? ReportRecorder { get; set; }

    public event Action<FfmpegProgressSnapshot>? ProgressChanged;

    /// <summary>
    /// Fired only when the active warning changes. The argument is null when the warning clears.
    /// </summary>
    public event Action<StreamHealthWarning?>? HealthChanged;

    /// <summary>Test and republish seam for the live health monitor.</summary>
    internal StreamHealthMonitor HealthMonitor => _healthMonitor;

    /// <summary>
    /// One-click Video quality step-down. Never called automatically — UI must invoke after a warning.
    /// A real reduction is written to <c>pulsecast.json</c> immediately so closing the app
    /// without another Go live keeps the stepped-down bitrate. A no-op at the floor is not saved.
    /// </summary>
    public StepDownResult ApplyVideoQualityStepDown(int currentBitrateKbps)
    {
        var result = _healthMonitor.ApplyStepDown(
            currentBitrateKbps,
            Validation.StreamConfigValidator.MinBitrateKbps);
        LastHealthWarning = null;
        ApplyVerticalStepDown(result);
        if (_activeConfig is not null)
        {
            _activeConfig.BitrateKbps = result.NewBitrateKbps;
        }

        if (result.NewBitrateKbps != result.PreviousBitrateKbps)
        {
            TryPersistSteppedDownBitrate(result.NewBitrateKbps);
        }

        return result;
    }

    /// <summary>
    /// Called from <see cref="RepublishAfterDisconnectAsync"/> so the new encode does not
    /// inherit the previous process's streak or <c>drop_frames</c> baseline.
    /// </summary>
    internal void ResetHealthAfterReconnect()
    {
        _healthMonitor.ResetTransientState();
        PublishPrimaryHealth(null);
    }

    private void TryPersistSteppedDownBitrate(int bitrateKbps)
    {
        try
        {
            if (!ConfigurationService.TryLoad(out var prefs))
            {
                // A corrupt or unreadable file must stay on disk. Saving defaults
                // would wipe the URL and encoder the user already stored.
                return;
            }

            prefs.BitrateKbps = bitrateKbps;
            ConfigurationService.Save(prefs);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // Preferences are non-essential. The in-memory bitrate still steps down.
        }
    }

    public string BuildPostStreamSummary() => BuildSessionHealthSummary();

    /// <summary>
    /// Starts publishing. For <see cref="CaptureInputKind.WindowsCapture"/>, pass a ready
    /// <paramref name="captureSession"/>; the service owns the CPU named-pipe bridge and flushes on stop/privacy.
    /// </summary>
    public async Task StartAsync(
        StreamConfig config,
        CancellationToken cancellationToken = default,
        CaptureSession? captureSession = null,
        bool ownsCaptureSession = false)
    {
        ArgumentNullException.ThrowIfNull(config);
        ObjectDisposedException.ThrowIf(_disposed, this);

        var gateHeld = false;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        gateHeld = true;
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (_startInFlight
                || Status is StreamStatus.Starting or StreamStatus.Running or StreamStatus.Reconnecting
                || Lanes.AnyBusy)
            {
                LastFailure = "Stream is already starting or running.";
                return;
            }

            if (!StreamConfigValidator.TryValidate(config, out var validationError))
            {
                LastFailure = validationError;
                SetStatus(StreamStatus.Failed);
                return;
            }

            if (config.InputKind == CaptureInputKind.WindowsCapture && captureSession is null)
            {
                LastFailure = "WindowsCapture requires an active CaptureSession (WGC + WASAPI).";
                SetStatus(StreamStatus.Failed);
                return;
            }

            if (!FfmpegLocator.TryResolve(FfmpegPath, out var resolvedFfmpeg))
            {
                LastFailure = FfmpegLocator.DescribeMissing();
                SetStatus(StreamStatus.Failed);
                return;
            }

            // Keep the caller's FfmpegPath setting (e.g. bare "ffmpeg"); use resolved path only for launch.
            _startInFlight = true;
            LastFailure = null;
            LastProgress = null;
            LastStderrRedacted = string.Empty;
            LastAlsoStderrRedacted = string.Empty;
            _primaryLaunchArgumentsRedacted = string.Empty;
            _alsoLaunchArgumentsRedacted = string.Empty;
            LaunchArgumentsRedacted = string.Empty;
            LastCaptureBridgeSummary = null;
            _sessionStreamKey = config.StreamKey;
            _alsoStreamKey = config.HasAlsoSendTo ? config.AlsoStreamKey : null;
            _activeConfig = CloneConfig(config);
            _recordingPaths = [];
            ApplyReplayStudioOutputs(config);
            AttachPreviewOutputs();
            _alsoConfig = null;
            _resolvedFfmpegPath = resolvedFfmpeg;
            _rtmpRetryCount = 0;
            _alsoRtmpRetryCount = 0;
            _firstRecordingPath = null;
            ContinuedRecordingPath = null;
            PrepareLanes(config);
            ReportRecorder?.Begin(config.StreamKey, config.AlsoStreamKey, config.ServerUrl, config.AlsoServerUrl);
            LastEncoderSelectionExplanation = null;
            LastEncoderSelection = null;
            LastHealthWarning = null;
            LastPostStreamSummary = string.Empty;
            var targetFps = config.CaptureFrameRate > 0 ? config.CaptureFrameRate : 30.0;
            _healthMonitor = new StreamHealthMonitor(targetFps);
            BeginVerticalHealth(targetFps);
            _healthMonitor.UsePacedFrames(() => _captureBridge?.Compositor.Telemetry is { } t
                ? new PacedFrameCounts(t.FreshFrames, t.RepeatedFrames, t.SkippedFrames)
                : null);
            _healthMonitor.TolerateRepeatedFrames();
            lock (_stderrGate)
            {
                _stderrCapture.Clear();
            }

            var generation = Interlocked.Increment(ref _generation);
            _sessionCts?.Dispose();
            _sessionCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var sessionToken = _sessionCts.Token;

            Lanes.Primary.SetStatus(StreamStatus.Starting);
            Lanes.Also?.SetStatus(StreamStatus.Starting);
            SetStatus(StreamStatus.Starting);

            (Process process, Task<int> exited)? launched = null;
            (Process process, Task<int> exited)? alsoLaunched = null;
            try
            {
                sessionToken.ThrowIfCancellationRequested();
                ThrowIfPrivacyEnding();

                // Hardware runtime probes are up to three sequential 12s encodes. Do not hold
                // the non-reentrant _gate across them, or Stop cannot cancel a stuck probe.
                // A pre-resolved encoder skips the probe and stays inside the gate so hardware
                // fallback can recreate the capture bridge without taking _gate again.
                var probeOutsideGate = string.IsNullOrWhiteSpace(config.ResolvedFfmpegEncoder);
                if (probeOutsideGate)
                {
                    _gate.Release();
                    gateHeld = false;
                }

                if (!await TryResolveEncoderAsync(config, resolvedFfmpeg, sessionToken).ConfigureAwait(false))
                {
                    await FailStartAsync(generation, gateHeld).ConfigureAwait(false);
                    if (!gateHeld)
                    {
                        return;
                    }

                    gateHeld = true;
                    return;
                }

                if (!gateHeld)
                {
                    await _gate.WaitAsync(sessionToken).ConfigureAwait(false);
                    gateHeld = true;
                    if (_disposed || Volatile.Read(ref _generation) != generation)
                    {
                        return;
                    }
                }

                if (_activeConfig is not null)
                {
                    _activeConfig.ResolvedFfmpegEncoder = config.ResolvedFfmpegEncoder;
                    _activeConfig.CompositionMode = config.CompositionMode;
                    _activeConfig.Encoder = config.Encoder;
                }

                ThrowIfPrivacyEnding();
                if (config.InputKind == CaptureInputKind.WindowsCapture)
                {
                    await AttachCaptureAsync(config, captureSession!, ownsCaptureSession, sessionToken)
                        .ConfigureAwait(false);
                    // Keep pipe paths on the session clone used for republish.
                    _activeConfig!.CaptureVideoPipePath = config.CaptureVideoPipePath;
                    _activeConfig.CaptureAudioPipePath = config.CaptureAudioPipePath;
                    _activeConfig.CaptureWidth = config.CaptureWidth;
                    _activeConfig.CaptureHeight = config.CaptureHeight;
                }

                // Only the launch waits use this token, so a publisher already running still quits gracefully.
                using var launchCts = CancellationTokenSource.CreateLinkedTokenSource(sessionToken);
                Interlocked.Exchange(ref _launchCts, launchCts);
                try
                {
                    ThrowIfPrivacyEnding();
                    ThrowIfCaptureFaulted();
                    launched = await LaunchPublisherWithOptionalHwFallbackAsync(
                            config,
                            resolvedFfmpeg,
                            launchCts.Token,
                            generation)
                        .ConfigureAwait(false);
                    _process = launched.Value.process;
                    Lanes.Primary.SetStatus(StreamStatus.Running);

                    if (config.HasAlsoSendTo)
                    {
                        ThrowIfPrivacyEnding();
                        ThrowIfCaptureFaulted();
                        alsoLaunched = await LaunchAlsoLaneAsync(config, resolvedFfmpeg, launchCts.Token, generation)
                            .ConfigureAwait(false);
                        _alsoProcess = alsoLaunched.Value.process;
                        Lanes.Also?.SetStatus(StreamStatus.Running);
                    }
                }
                catch (Exception) when (CaptureFaultEndedLaunch(sessionToken))
                {
                    ThrowIfCaptureFaulted();
                    throw;
                }
                finally
                {
                    Interlocked.Exchange(ref _launchCts, null);
                }

                PublishAggregateStatus();

                _ = ObserveExitAsync(launched.Value.process, launched.Value.exited, generation, config.StreamKey);
                if (alsoLaunched is not null)
                {
                    _ = ObserveAlsoExitAsync(
                        alsoLaunched.Value.process,
                        alsoLaunched.Value.exited,
                        generation,
                        _alsoStreamKey ?? config.AlsoStreamKey);
                }
            }
            catch (OperationCanceledException)
            {
                if (!gateHeld)
                {
                    await _gate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
                    gateHeld = true;
                }

                await CleanupCaptureAsync().ConfigureAwait(false);
                await CleanupAlsoProcessAsync(alsoLaunched?.process, config.AlsoStreamKey).ConfigureAwait(false);
                await CleanupProcessAsync(launched?.process, config.StreamKey).ConfigureAwait(false);
                // A later stop must not clean this process up again and re-redact stderr without the keys.
                _process = null;
                _alsoProcess = null;
                VirtualCamera.Stop();
                DetachPreviewOutputs();
                ClearSessionLaunchState();
                if (Volatile.Read(ref _generation) == generation && Status != StreamStatus.Stopped)
                {
                    LastFailure = "Start was canceled.";
                    Lanes.ResetAllStopped();
                    SetStatus(StreamStatus.Stopped);
                }
            }
            catch (Exception ex)
            {
                if (!gateHeld)
                {
                    await _gate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
                    gateHeld = true;
                }

                await CleanupCaptureAsync().ConfigureAwait(false);
                await CleanupAlsoProcessAsync(alsoLaunched?.process, config.AlsoStreamKey).ConfigureAwait(false);
                await CleanupProcessAsync(launched?.process, config.StreamKey).ConfigureAwait(false);
                // A later stop must not clean this process up again and re-redact stderr without the keys.
                _process = null;
                _alsoProcess = null;
                VirtualCamera.Stop();
                DetachPreviewOutputs();
                ClearSessionLaunchState();
                if (Volatile.Read(ref _generation) == generation && Status != StreamStatus.Stopped)
                {
                    LastFailure = DiagnosticRedactor.RedactException(ex, SessionSecrets(config));
                    Lanes.Primary.SetFailed(LastFailure ?? "Start failed.");
                    Lanes.Also?.SetFailed(LastFailure ?? "Start failed.");
                    SetStatus(StreamStatus.Failed);
                }
            }
        }
        finally
        {
            _startInFlight = false;
            if (gateHeld)
            {
                try { _gate.Release(); } catch (ObjectDisposedException) { /* dispose raced */ }
            }
        }
    }

    /// <summary>
    /// Mark start failed. When <paramref name="gateHeld"/> is false the caller already dropped
    /// <c>_gate</c> for the encoder probe, so this method takes and releases it.
    /// </summary>
    private async Task FailStartAsync(int generation, bool gateHeld)
    {
        if (!gateHeld)
        {
            await _gate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        }

        try
        {
            if (Volatile.Read(ref _generation) != generation)
            {
                return;
            }

            await CleanupCaptureAsync().ConfigureAwait(false);
            await CleanupAlsoProcessAsync(_alsoProcess, _alsoStreamKey).ConfigureAwait(false);
            _alsoProcess = null;
            VirtualCamera.Stop();
            DetachPreviewOutputs();
            ClearSessionLaunchState();
            if (Status != StreamStatus.Stopped)
            {
                if (string.IsNullOrWhiteSpace(LastFailure))
                {
                    LastFailure = "Start failed.";
                }

                Lanes.Primary.SetFailed(LastFailure);
                Lanes.Also?.SetFailed(LastFailure);
                SetStatus(StreamStatus.Failed);
            }
        }
        finally
        {
            if (!gateHeld)
            {
                try { _gate.Release(); } catch (ObjectDisposedException) { /* ignore */ }
            }
        }
    }

    /// <summary>Immediate privacy-off: flush capture queues, stop admitting samples, clear preview.</summary>
    public void PrivacyOff()
    {
        // Preview cover first so the UI never shows a stale composite after the click.
        PhoneCamera.SetHidden(true);
        Preview.ShowPrivacyCover();
        VerticalPreview.ShowPrivacyCover();
        Studio.SetPrivacyCover(true);
        VirtualCamera.ClearFrame();
        Replay.Flush();
        _captureSession?.PrivacyOff();
        HidePreview();
        LastCaptureBridgeSummary = _captureSession?.Copies.SummarizeWith(_captureBridge?.Compositor.Telemetry);
    }

    /// <summary>True when an encoder process has exited before its exit was reported as a status.</summary>
    internal bool EncoderExited => HasExited(_process) || HasExited(_alsoProcess);

    private static bool HasExited(Process? process)
    {
        try { return process?.HasExited == true; }
        catch (InvalidOperationException) { return true; }
    }

    private volatile bool _privacyEnding;
    private CancellationTokenSource? _launchCts;

    /// <summary>
    /// Hides everything now and keeps it hidden through teardown, including a start still in progress.
    /// The caller then stops the session with <see cref="StopAsync"/>.
    /// </summary>
    internal void PrivacyOffForStop()
    {
        _privacyEnding = true;
        PrivacyOff();
        try { Volatile.Read(ref _launchCts)?.Cancel(); } catch (ObjectDisposedException) { /* launch finished */ }
    }

    /// <summary>Lifts any privacy cover before the next start.</summary>
    internal void ReleasePrivacyCover()
    {
        _privacyEnding = false;
        if (Preview.IsPrivacyCoverVisible) Preview.ClearPrivacyCover();
        if (VerticalPreview.IsPrivacyCoverVisible) VerticalPreview.ClearPrivacyCover();
        if (Studio.IsPrivacyCoverVisible) Studio.SetPrivacyCover(false);
        PhoneCamera.SetHidden(false);
    }

    private void ThrowIfPrivacyEnding()
    {
        if (_privacyEnding)
        {
            PrivacyOff();
            throw new OperationCanceledException("Start was canceled by privacy off.");
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Interlocked.Increment(ref _generation);

            // Privacy flush before tearing down pipes/process so no stale frames escape.
            _captureSession?.PrivacyOff();
            LastCaptureBridgeSummary = _captureSession?.Copies.SummarizeWith(_captureBridge?.Compositor.Telemetry);
            await CleanupCaptureAsync().ConfigureAwait(false);

            var alsoProcess = _alsoProcess;
            _alsoProcess = null;
            var alsoSecret = _alsoStreamKey;
            await CleanupAlsoProcessAsync(alsoProcess, alsoSecret).ConfigureAwait(false);

            var process = _process;
            _process = null;
            var secret = _sessionStreamKey;
            await CleanupProcessAsync(process, secret).ConfigureAwait(false);
            ClearSessionLaunchState();

            // Cancel after cleanup so drains can still read graceful-quit output to EOF.
            try { _sessionCts?.Cancel(); } catch { /* ignore */ }

            Lanes.ResetAllStopped();
            VirtualCamera.Stop();
            DetachPreviewOutputs();
            if (Status != StreamStatus.Stopped)
            {
                SetStatus(StreamStatus.Stopped);
            }
        }
        finally
        {
            try { _gate.Release(); } catch (ObjectDisposedException) { /* dispose raced */ }
        }
    }

    private async Task AttachCaptureAsync(
        StreamConfig config,
        CaptureSession captureSession,
        bool ownsCaptureSession,
        CancellationToken sessionToken)
    {
        var fromPreview = await TakeOverPreviewAsync(captureSession).ConfigureAwait(false);
        _captureSession = captureSession;
        _ownsCaptureSession = ownsCaptureSession || fromPreview;

        var width = BgraScaler.EvenFloor(
            config.CaptureWidth > 0 ? config.CaptureWidth : Math.Max(2, captureSession.Video?.Width ?? 1280));
        var height = BgraScaler.EvenFloor(
            config.CaptureHeight > 0 ? config.CaptureHeight : Math.Max(2, captureSession.Video?.Height ?? 720));
        config.CaptureWidth = width;
        config.CaptureHeight = height;

        var frameRate = config.CaptureFrameRate > 0 ? config.CaptureFrameRate : 30;
        if (!_privacyEnding && !fromPreview)
        {
            Preview.ClearPrivacyCover();
            VerticalPreview.ClearPrivacyCover();
            Studio.SetPrivacyCover(false);
            PhoneCamera.SetHidden(false);
            if (_privacyEnding)
            {
                PhoneCamera.SetHidden(true);
            }
        }

        AttachPreviewOutputs();
        var bridge = new CapturePipeBridge(
            captureSession,
            width,
            height,
            frameRate,
            config.CompositionMode,
            Preview,
            Layers,
            Vertical,
            VerticalPreview,
            publishVertical: config.HasAlsoSendTo);
        bridge.AlignStartupTimelines();
        bridge.BeginAccept();
        config.CaptureVideoPipePath = bridge.VideoPipePath;
        config.CaptureAudioPipePath = bridge.AudioPipePath;
        _captureBridge = bridge;

        captureSession.PhoneAudio = PhoneCamera.Feed;
        if (fromPreview)
        {
            // Screen and cameras keep running; only sound starts now.
            await captureSession.ContinueFromPreviewAsync(sessionToken).ConfigureAwait(false);
            ThrowIfPrivacyEnding();
            if (captureSession.HasFatalFault || captureSession.Privacy.IsPrivacyOff)
            {
                throw new InvalidOperationException(
                    captureSession.LastFailure ?? "Capture stopped while starting. Try again.");
            }

            return;
        }

        captureSession.CaptureFaulted += OnCaptureFaulted;
        await captureSession.StartAsync(sessionToken).ConfigureAwait(false);
        ThrowIfPrivacyEnding();
        _cameraPump = CameraFrames;
        await CameraFrames.StartAsync(captureSession.Privacy, captureSession.Copies, sessionToken)
            .ConfigureAwait(false);
    }

    private void OnCaptureFaulted()
    {
        LastFailure = _captureSession?.LastFailure ?? "Capture source closed or audio device lost.";
        LastCaptureBridgeSummary = _captureSession?.Copies.SummarizeWith(_captureBridge?.Compositor.Telemetry);
        SetStatus(StreamStatus.Failed);
        var failureMessage = LastFailure;
        CancelLaunchForCaptureFault();
        _ = StopPreservingFailedAsync(failureMessage);
    }

    private async Task StopPreservingFailedAsync(string? failureMessage)
    {
        try
        {
            await StopAsync().ConfigureAwait(false);
        }
        catch
        {
            // Observe StopAsync from the fault path; Failed is re-asserted below.
        }

        LastFailure = failureMessage;
        SetStatus(StreamStatus.Failed);
    }

    private async Task CleanupCaptureAsync()
    {
        await StopPreviewCoreAsync().ConfigureAwait(false);
        var bridge = _captureBridge;
        _captureBridge = null;
        var session = _captureSession;
        var owns = _ownsCaptureSession;
        _captureSession = null;
        _ownsCaptureSession = false;

        if (session is not null)
        {
            session.CaptureFaulted -= OnCaptureFaulted;
            ReportRecorder?.CaptureFinished(bridge?.Compositor.Telemetry, session.Copies);
            LastCaptureBridgeSummary = session.Copies.SummarizeWith(bridge?.Compositor.Telemetry);
            try
            {
                // The monitor outlives bridge replacements, so its history covers the whole session.
                foreach (var e in SessionHealthEvents())
                {
                    if (e.Kind != StreamHealthKind.StepDownApplied)
                    {
                        bridge?.Compositor.Telemetry.RecordHealthEvent($"{e.AtUtc:O} {e.Kind} {e.Detail}");
                    }
                }

                if (bridge is not null && _verticalHealth is { } vertical)
                {
                    bridge.Compositor.Telemetry.VerticalEncoder = vertical.Load;
                }

                LastTelemetryReportPath = bridge?.Compositor.Telemetry.WriteSessionReport(session.Copies);
                if (!string.IsNullOrWhiteSpace(LastTelemetryReportPath))
                {
                    LastCaptureBridgeSummary = (LastCaptureBridgeSummary ?? string.Empty)
                        + " | telemetry_json=" + LastTelemetryReportPath;
                }
            }
            catch
            {
                // Telemetry write must not block teardown.
            }
        }

        // Stop camera frames and the pipe pump before clearing slots so a late
        // compose cannot republish after ResetIdle.
        if (_cameraPump is not null)
        {
            try { await _cameraPump.StopAsync().ConfigureAwait(false); } catch { /* ignore */ }
            _cameraPump = null;
        }

        if (bridge is not null)
        {
            try { await bridge.DisposeAsync().ConfigureAwait(false); } catch { /* ignore */ }
        }

        if (session is not null)
        {
            await EndPreviewPumpAsync(session).ConfigureAwait(false);
        }

        if (_privacyEnding)
        {
            Preview.ShowPrivacyCover();
            VerticalPreview.ShowPrivacyCover();
            Studio.SetPrivacyCover(true);
            Replay.Flush();
        }
        else
        {
            Preview.ResetIdle();
            VerticalPreview.ResetIdle();
        }

        // Every way capture ends comes through here, including a publisher that exits on its own.
        Replay.EndTimeline();

        if (session is not null)
        {
            try { await session.StopAsync().ConfigureAwait(false); } catch { /* ignore */ }
            if (owns)
            {
                try { await session.DisposeAsync().ConfigureAwait(false); } catch { /* ignore */ }
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        PhoneCamera.Stop();
        // Always take the gate via StopAsync so an in-flight Start cannot orphan a child.
        try
        {
            await StopAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
            // Gate already disposed by a concurrent dispose.
        }

        _sessionCts?.Dispose();
        try { await CameraFrames.DisposeAsync().ConfigureAwait(false); } catch { /* ignore */ }
        Layouts.DetachCameras();
        Cameras.Dispose();
        Lanes.Dispose();
        DetachPreviewOutputs();
        Replay.Dispose();
        VirtualCamera.Dispose();
        Studio.Dispose();
        _gate.Dispose();
    }

    private async Task ObserveExitAsync(Process process, Task<int> exited, int generation, string streamKey)
    {
        try
        {
            var observed = Stopwatch.GetTimestamp();
            var code = await exited.ConfigureAwait(false);
            var uptime = Stopwatch.GetElapsedTime(observed);
            if (Volatile.Read(ref _generation) != generation)
            {
                return;
            }

            await AwaitDrainsAsync(DrainDeadline).ConfigureAwait(false);
            PublishStderr(streamKey);

            var attemptRepublish = false;
            StreamConfig? republishConfig = null;
            string? republishFfmpeg = null;

            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (Volatile.Read(ref _generation) != generation)
                {
                    return;
                }

                if (!ReferenceEquals(_process, process))
                {
                    return;
                }

                _process = null;
                try { process.Dispose(); } catch { /* ignore */ }
                var alsoStillActive = IsAlsoLaneActive();

                if (code == 0)
                {
                    Lanes.Primary.Reset(StreamStatus.Stopped);
                    if (!alsoStillActive)
                    {
                        await CleanupCaptureAsync().ConfigureAwait(false);
                        ClearSessionLaunchState();
                        SetStatus(StreamStatus.Stopped);
                    }
                    else
                    {
                        PublishAggregateStatus();
                    }

                    return;
                }

                if (ShouldFallBackAfterExit(_activeConfig, _primaryLaunchedEncoder, code, LastStderrRedacted))
                {
                    var fallbackConfig = _activeConfig!;
                    var fallbackFfmpeg = _resolvedFfmpegPath!;
                    FallBackAfterExit(fallbackConfig, _primaryLaunchedEncoder!, code);
                    LastFailure = null;
                    Lanes.Primary.SetStatus(StreamStatus.Reconnecting);
                    PublishAggregateStatus();
                    // Yields first, so the relaunch runs after this observer releases _gate.
                    _ = Task.Run(() => RelaunchWithFallbackAsync(
                        false, fallbackConfig, fallbackFfmpeg, generation, streamKey, code));
                    return;
                }

                _rtmpRetryCount = RetriesUsed(_rtmpRetryCount, _primaryDelivered, uptime);
                if (ShouldAttemptRtmpRepublish(code))
                {
                    // Reconnecting under the gate, then release so Stop can cancel
                    // while pipes/process relaunch (must not hold _gate across connect wait).
                    // The attempt counter increments per try inside the retry loop so a thrown
                    // republish does not skip the attempts still remaining.
                    LastFailure = null;
                    republishConfig = _activeConfig;
                    republishFfmpeg = _resolvedFfmpegPath;
                    attemptRepublish = republishConfig is not null && republishFfmpeg is not null;
                    if (attemptRepublish)
                    {
                        Lanes.Primary.SetStatus(StreamStatus.Reconnecting);
                        PublishAggregateStatus();
                    }
                }

                if (!attemptRepublish)
                {
                    LastFailure = DiagnosticRedactor.Redact(FfmpegExitMessage.Describe(code), SessionSecrets(streamKey));
                    Lanes.Primary.SetFailed(LastFailure ?? "Primary destination failed.");
                    if (!alsoStillActive)
                    {
                        await CleanupCaptureAsync().ConfigureAwait(false);
                        ClearSessionLaunchState();
                        SetStatus(StreamStatus.Failed);
                    }
                    else
                    {
                        // One destination failed — keep the other lane alive.
                        PublishAggregateStatus();
                    }
                }
            }
            finally
            {
                try { _gate.Release(); } catch (ObjectDisposedException) { /* ignore */ }
            }

            if (!attemptRepublish || republishConfig is null || republishFfmpeg is null)
            {
                return;
            }

            var remaining = Math.Max(0, MaxRtmpRepublishAttempts) - _rtmpRetryCount;
            if (remaining <= 0)
            {
                return;
            }

            try
            {
                var sessionToken = _sessionCts?.Token ?? CancellationToken.None;
                await RepublishRetry.RunAsync(
                    remaining,
                    async (_, _) =>
                    {
                        _rtmpRetryCount++;
                        await RepublishAfterDisconnectAsync(
                                republishConfig,
                                republishFfmpeg,
                                generation,
                                streamKey)
                            .ConfigureAwait(false);
                    },
                    sessionToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Stop canceled the session. Do not burn the attempts still remaining.
            }
            catch (Exception ex)
            {
                if (Volatile.Read(ref _generation) != generation)
                {
                    return;
                }

                await MarkRepublishFailedAsync(generation, streamKey, code, ex).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            if (Volatile.Read(ref _generation) != generation)
            {
                return;
            }

            LastFailure = DiagnosticRedactor.RedactException(ex, SessionSecrets(streamKey));
            Lanes.Primary.SetFailed(LastFailure ?? "Primary destination failed.");
            PublishAggregateStatus();
        }
    }

    private async Task RepublishAfterDisconnectAsync(
        StreamConfig config,
        string resolvedFfmpeg,
        int generation,
        string streamKey,
        bool immediate = false)
    {
        (Process process, Task<int> exited)? relaunch = null;
        try
        {
            if (Volatile.Read(ref _generation) != generation)
            {
                return;
            }

            // New FFmpeg process: drop streak and drop_frames baseline, keep the event log.
            ResetHealthAfterReconnect();

            var sessionToken = _sessionCts?.Token ?? CancellationToken.None;
            sessionToken.ThrowIfCancellationRequested();

            lock (_stderrGate)
            {
                _stderrCapture.Clear();
            }

            LastProgress = null;
            LastStderrRedacted = string.Empty;

            if (!immediate)
            {
                await WaitBeforeRepublishAsync(_rtmpRetryCount, sessionToken).ConfigureAwait(false);
            }

            ThrowIfPrivacyEnding();

            if (config.InputKind == CaptureInputKind.WindowsCapture)
            {
                // Dual output shares one bridge; recreating it would kill the also-send-to lane.
                if (!IsAlsoLaneActive())
                {
                    await RecreateCaptureBridgeAsync(config, generation).ConfigureAwait(false);
                }
                else if (_captureBridge is { PublishesVertical: true } shared)
                {
                    // The old landscape pipes cannot accept a second client.
                    shared.ReopenLandscapePipes();
                    config.CaptureVideoPipePath = shared.VideoPipePath;
                    config.CaptureAudioPipePath = shared.AudioPipePath;
                }
            }

            if (!immediate)
            {
                KeepEarlierRecording(config);
            }

            relaunch = await LaunchPublisherAsync(config, resolvedFfmpeg, sessionToken).ConfigureAwait(false);

            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (Volatile.Read(ref _generation) != generation)
                {
                    await CleanupProcessAsync(relaunch.Value.process, streamKey).ConfigureAwait(false);
                    return;
                }

                _process = relaunch.Value.process;
                _sessionStreamKey = config.StreamKey;
                Lanes.Primary.SetStatus(StreamStatus.Running);
                PublishAggregateStatus();
                _ = ObserveExitAsync(relaunch.Value.process, relaunch.Value.exited, generation, config.StreamKey);
                relaunch = null; // ownership transferred to session observer
            }
            finally
            {
                try { _gate.Release(); } catch (ObjectDisposedException) { /* ignore */ }
            }
        }
        catch (Exception republishEx)
        {
            if (relaunch is not null)
            {
                await CleanupProcessAsync(relaunch.Value.process, streamKey).ConfigureAwait(false);
            }

            if (republishEx is OperationCanceledException)
            {
                throw;
            }

            // Stop bumped the generation and owns the outcome. Returning (instead of
            // throwing) keeps the retry loop from starting another attempt.
            if (Volatile.Read(ref _generation) != generation)
            {
                return;
            }

            throw;
        }
    }

    private async Task MarkRepublishFailedAsync(
        int generation,
        string streamKey,
        int disconnectCode,
        Exception ex)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (Volatile.Read(ref _generation) != generation)
            {
                return;
            }

            LastFailure = DiagnosticRedactor.Redact(
                FfmpegExitMessage.Describe(disconnectCode) + " Republish failed: " + ex.Message,
                SessionSecrets(streamKey));
            Lanes.Primary.SetFailed(LastFailure ?? "Primary republish failed.");
            if (!IsAlsoLaneActive())
            {
                await CleanupCaptureAsync().ConfigureAwait(false);
                ClearSessionLaunchState();
                SetStatus(StreamStatus.Failed);
            }
            else
            {
                PublishAggregateStatus();
            }
        }
        finally
        {
            try { _gate.Release(); } catch (ObjectDisposedException) { /* ignore */ }
        }
    }

    /// <summary>
    /// Test seam. Null uses Winsock disconnect codes. Tests set this so a portable
    /// exit code can exercise <see cref="RepublishAfterDisconnectAsync"/> off Windows.
    /// </summary>
    internal Func<int, bool>? TransientDisconnectOverride { get; set; }

    private bool ShouldAttemptRtmpRepublish(int exitCode)
        => AutoRepublishOnRtmpDisconnect
           && _rtmpRetryCount < Math.Max(0, MaxRtmpRepublishAttempts)
           && IsRetryableExit(exitCode, _rtmpRetryCount, _primaryDelivered)
           && _activeConfig is not null
           && _resolvedFfmpegPath is not null
           && (_activeConfig.InputKind != CaptureInputKind.WindowsCapture || _captureSession is not null);

    private async Task<bool> TryResolveEncoderAsync(
        StreamConfig config,
        string resolvedFfmpeg,
        CancellationToken cancellationToken)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(config.ResolvedFfmpegEncoder))
            {
                config.ResolvedFfmpegEncoder = FfmpegCommandBuilder.ResolveEncoder(config);
                LastEncoderSelectionExplanation =
                    $"Using pre-resolved FFmpeg encoder id '{config.ResolvedFfmpegEncoder}'.";
                LastEncoderSelection = new EncoderSelectionResult(
                    config.Encoder,
                    config.Encoder,
                    config.ResolvedFfmpegEncoder,
                    FellBack: false,
                    Explanation: LastEncoderSelectionExplanation,
                    Array.Empty<EncoderCapability>());
                return true;
            }

            config.Encoder = EncoderLabels.NormalizeSaved(config.Encoder);
            var probe = await ProbeEncodersAsync(resolvedFfmpeg, cancellationToken).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(probe.Failure) && probe.EncoderIds.Count == 0)
            {
                LastFailure = "FFmpeg encoder probe failed: " + probe.Failure;
                return false;
            }

            var selection = EncoderSelectionPolicy.Select(config.Encoder, probe, AllowEncoderFallback);
            LastEncoderSelection = selection;
            if (string.IsNullOrWhiteSpace(selection.FfmpegId))
            {
                LastFailure = selection.Explanation;
                return false;
            }

            config.Encoder = selection.SelectedLabel;
            config.ResolvedFfmpegEncoder = selection.FfmpegId;
            LastEncoderSelectionExplanation = selection.Explanation;
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LastFailure = "Encoder selection failed: " + ex.Message;
            return false;
        }
    }

    private async Task<FfmpegProbeResult> ProbeEncodersAsync(string resolvedFfmpeg, CancellationToken cancellationToken)
    {
        if (EncoderProbe is null &&
            _cachedEncoderProbe is { } cached &&
            string.IsNullOrWhiteSpace(cached.Failure) &&
            string.Equals(_cachedEncoderProbePath, resolvedFfmpeg, StringComparison.OrdinalIgnoreCase))
        {
            return cached;
        }

        var probe = EncoderProbe ?? new FfmpegProbe();
        var result = await probe
            .ProbeAsync(resolvedFfmpeg, cancellationToken, verifyHardwareRuntime: true)
            .ConfigureAwait(false);
        if (EncoderProbe is null && string.IsNullOrWhiteSpace(result.Failure) && !result.FallbackRuntimeFailed)
        {
            _cachedEncoderProbe = result;
            _cachedEncoderProbePath = resolvedFfmpeg;
        }

        return result;
    }

    /// <summary>
    /// Launches FFmpeg; if a hardware encoder dies during pipe connect and fallback is allowed,
    /// retries once with h264_mf (when h264_mf remains available per last selection caps).
    /// </summary>
    private async Task<(Process process, Task<int> exited)> LaunchPublisherWithOptionalHwFallbackAsync(
        StreamConfig config,
        string resolvedFfmpeg,
        CancellationToken sessionToken,
        int generation)
    {
        try
        {
            return await LaunchPublisherAsync(config, resolvedFfmpeg, sessionToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ShouldRetryLaunchWithWindows(config, ex) && _captureSession?.HasFatalFault != true)
        {
            ThrowIfPrivacyEnding();
            if (!FallbackEncoderAvailable)
            {
                throw;
            }

            var prior = config.ResolvedFfmpegEncoder ?? config.Encoder;
            UseFallbackEncoder(config, prior, $"Hardware encode failed at launch ({prior}): {ex.Message}.");

            if (config.InputKind == CaptureInputKind.WindowsCapture && _captureSession is not null)
            {
                // StartAsync already holds _gate. RecreateCaptureBridgeAsync waits on that
                // same non-reentrant semaphore so Stop can interrupt a disconnected relaunch.
                // Taking it again here deadlocks: start stays Starting and Stop waits forever.
                // Republish calls RecreateCaptureBridgeAsync only when it does not hold _gate.
                await RecreateCaptureBridgeUnderHeldGateAsync(config, generation).ConfigureAwait(false);
            }

            ThrowIfPrivacyEnding();
            return await LaunchPublisherAsync(config, resolvedFfmpeg, sessionToken).ConfigureAwait(false);
        }
    }

    private bool ShouldRetryLaunchWithWindows(StreamConfig config, Exception ex)
    {
        if (!AllowEncoderFallback)
        {
            return false;
        }

        var id = config.ResolvedFfmpegEncoder ?? string.Empty;
        if (!FfmpegProbe.IsHardwareEncoderId(id))
        {
            return false;
        }

        // Connect/init failures are the usual "listed in -encoders but GPU missing" path.
        return ex is InvalidOperationException or TimeoutException or IOException;
    }

    private async Task<(Process process, Task<int> exited)> LaunchPublisherCoreAsync(
        StreamConfig config,
        string resolvedFfmpeg,
        CancellationToken sessionToken)
    {
        Process? candidate = null;
        try
        {
            if (config.RecordLocally && !string.IsNullOrWhiteSpace(config.LocalRecordingPath))
            {
                LocalRecordingPaths.EnsureParentDirectory(config.LocalRecordingPath);
            }

            var argumentList = FfmpegCommandBuilder.BuildArgumentList(config);
            _primaryDelivered = false;
            _primaryLaunchedEncoder = config.ResolvedFfmpegEncoder;
            _primaryLaunchArgumentsRedacted = FfmpegCommandBuilder.BuildDiagnosticSummary(config);
            if (LastEncoderSelection is { } enc)
            {
                _primaryLaunchArgumentsRedacted += " | encoder=" + enc.SelectedLabel +
                                          " (" + enc.FfmpegId + ")" +
                                          (enc.FellBack ? " fallback" : string.Empty) +
                                          " — " + enc.Explanation;
            }

            if (_captureSession is not null)
            {
                _primaryLaunchArgumentsRedacted += " | " + _captureSession.Copies.SummarizeWith(
                    _captureBridge?.Compositor.Telemetry);
            }

            PublishLaunchArgumentsRedacted();

            var startInfo = new ProcessStartInfo
            {
                FileName = resolvedFfmpeg,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            foreach (var argument in argumentList)
            {
                startInfo.ArgumentList.Add(argument);
            }

            candidate = _processFactory(startInfo);
            candidate.EnableRaisingEvents = true;
            var exitedTcs = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
            var started = candidate;
            started.Exited += (_, _) =>
            {
                try { exitedTcs.TrySetResult(started.ExitCode); }
                catch { exitedTcs.TrySetResult(-1); }
            };

            if (!started.Start())
            {
                throw new InvalidOperationException("FFmpeg process failed to start.");
            }

            // Drains read until EOF (child exit). Do not cancel them when Stop begins —
            // graceful-quit output (progress=end / errors) must still be captured.
            if (started.StartInfo.RedirectStandardOutput)
            {
                ReportRecorder?.EncoderStarted();
                _stdoutDrainTask = DedicatedThread.Run(() => DrainStdout(started));
            }

            if (started.StartInfo.RedirectStandardError)
            {
                var streamKey = config.StreamKey;
                _stderrDrainTask = DedicatedThread.Run(() => DrainStderr(started, streamKey));
            }

            if (_captureBridge is not null)
            {
                try
                {
                    await _captureBridge
                        .CompleteConnectAndPumpAsync(TimeSpan.FromSeconds(15), sessionToken, exitedTcs.Task)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!sessionToken.IsCancellationRequested)
                {
                    throw new TimeoutException("Capture named pipes did not connect within 15 seconds.");
                }
            }

            var owned = started;
            candidate = null; // ownership transferred to caller
            return (owned, WatchForStall(config, owned, exitedTcs.Task, vertical: false));
        }
        catch
        {
            if (candidate is not null)
            {
                await CleanupProcessAsync(candidate, config.StreamKey).ConfigureAwait(false);
            }

            throw;
        }
    }

    /// <summary>
    /// Republish path. Caller must not hold <c>_gate</c>. BeginAccept runs outside the gate
    /// so Stop can cancel; the new bridge is published only after the gate is acquired.
    /// </summary>
    private async Task RecreateCaptureBridgeAsync(StreamConfig config, int generation)
    {
        var bridge = await OpenReplacementCaptureBridgeAsync(config, generation).ConfigureAwait(false);
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await CommitReplacementCaptureBridgeAsync(config, generation, bridge).ConfigureAwait(false);
        }
        finally
        {
            try { _gate.Release(); } catch (ObjectDisposedException) { /* ignore */ }
        }
    }

    /// <summary>
    /// Hardware-fallback path used while <see cref="StartAsync"/> already holds <c>_gate</c>.
    /// </summary>
    private async Task RecreateCaptureBridgeUnderHeldGateAsync(StreamConfig config, int generation)
    {
        var bridge = await OpenReplacementCaptureBridgeAsync(config, generation).ConfigureAwait(false);
        await CommitReplacementCaptureBridgeAsync(config, generation, bridge).ConfigureAwait(false);
    }

    private async Task<CapturePipeBridge> OpenReplacementCaptureBridgeAsync(StreamConfig config, int generation)
    {
        var session = _captureSession;
        if (session is null)
        {
            throw new InvalidOperationException("WindowsCapture republish requires an active CaptureSession.");
        }

        if (Volatile.Read(ref _generation) != generation)
        {
            throw new OperationCanceledException("Republish canceled before capture bridge recreate.");
        }

        var oldBridge = _captureBridge;
        _captureBridge = null;
        if (oldBridge is not null)
        {
            ReportRecorder?.KeepLatency(oldBridge.Compositor.Telemetry);
            try { await oldBridge.DisposeAsync().ConfigureAwait(false); } catch { /* ignore */ }
        }

        var width = BgraScaler.EvenFloor(
            config.CaptureWidth > 0 ? config.CaptureWidth : Math.Max(2, session.Video?.Width ?? 1280));
        var height = BgraScaler.EvenFloor(
            config.CaptureHeight > 0 ? config.CaptureHeight : Math.Max(2, session.Video?.Height ?? 720));

        var frameRate = config.CaptureFrameRate > 0 ? config.CaptureFrameRate : 30;
        if (!_privacyEnding)
        {
            Preview.ClearPrivacyCover();
            VerticalPreview.ClearPrivacyCover();
            Studio.SetPrivacyCover(false);
        }

        AttachPreviewOutputs();
        var bridge = new CapturePipeBridge(
            session,
            width,
            height,
            frameRate,
            config.CompositionMode,
            Preview,
            Layers,
            Vertical,
            VerticalPreview,
            publishVertical: Lanes.DualEnabled || (_activeConfig?.HasAlsoSendTo ?? false));
        try
        {
            bridge.AlignStartupTimelines();
            bridge.BeginAccept();
        }
        catch
        {
            try { await bridge.DisposeAsync().ConfigureAwait(false); } catch { /* ignore */ }
            throw;
        }

        return bridge;
    }

    /// <summary>Caller must already hold <c>_gate</c> (start fallback or republish commit).</summary>
    private async Task CommitReplacementCaptureBridgeAsync(
        StreamConfig config,
        int generation,
        CapturePipeBridge bridge)
    {
        // Stop can run CleanupCapture while BeginAccept is in flight on the republish path.
        // Only publish the new bridge if this generation is still current.
        if (Volatile.Read(ref _generation) != generation || _captureSession is null)
        {
            try { await bridge.DisposeAsync().ConfigureAwait(false); } catch { /* ignore */ }
            throw new OperationCanceledException("Republish canceled during capture bridge recreate.");
        }

        config.CaptureWidth = bridge.VideoWidth;
        config.CaptureHeight = bridge.VideoHeight;
        config.CaptureVideoPipePath = bridge.VideoPipePath;
        config.CaptureAudioPipePath = bridge.AudioPipePath;
        _captureBridge = bridge;

        if (_activeConfig is not null)
        {
            _activeConfig.CaptureVideoPipePath = config.CaptureVideoPipePath;
            _activeConfig.CaptureAudioPipePath = config.CaptureAudioPipePath;
            _activeConfig.CaptureWidth = bridge.VideoWidth;
            _activeConfig.CaptureHeight = bridge.VideoHeight;
        }
    }

    private void ClearSessionLaunchState()
    {
        LastPostStreamSummary = BuildSessionHealthSummary();
        _sessionStreamKey = null;
        _alsoStreamKey = null;
        _activeConfig = null;
        _alsoConfig = null;
        _resolvedFfmpegPath = null;
        _rtmpRetryCount = 0;
        _alsoRtmpRetryCount = 0;
        _alsoLaunchArgumentsRedacted = string.Empty;
    }

    private void PublishLaunchArgumentsRedacted()
    {
        if (string.IsNullOrWhiteSpace(_alsoLaunchArgumentsRedacted))
        {
            LaunchArgumentsRedacted = _primaryLaunchArgumentsRedacted;
            return;
        }

        LaunchArgumentsRedacted = string.IsNullOrWhiteSpace(_primaryLaunchArgumentsRedacted)
            ? "also: " + _alsoLaunchArgumentsRedacted
            : _primaryLaunchArgumentsRedacted + " | also: " + _alsoLaunchArgumentsRedacted;
    }

    private void PrepareLanes(StreamConfig config)
    {
        LastVerticalRecordingPath = null;
        _verticalStartFailed = false;
        _verticalStalled = false;
        Lanes.DisableAlso();
        Lanes.Primary.DestinationLabel = config.Destination;
        Lanes.Primary.Reset(StreamStatus.Stopped);
        if (config.HasAlsoSendTo)
        {
            Lanes.EnableAlso(config.AlsoSendTo);
            // Vertical canvas must be on for the also-send-to portrait encode path.
            Vertical.Enabled = true;
        }
    }

    private void PublishAggregateStatus()
    {
        SetStatus(Lanes.AggregateStatus);
    }

    // A lane waiting to reconnect has no process but still needs the session.
    private bool IsAlsoLaneActive()
        => Lanes.Also?.Status == StreamStatus.Reconnecting
           || (_alsoProcess is not null
               && Lanes.Also is not null
               && Lanes.Also.Status is StreamStatus.Starting or StreamStatus.Running);

    private bool IsPrimaryLaneActive()
        => Lanes.Primary.Status == StreamStatus.Reconnecting
           || (_process is not null
               && Lanes.Primary.Status is StreamStatus.Starting or StreamStatus.Running);

    private bool ShouldAttemptAlsoRtmpRepublish(int exitCode)
        => AutoRepublishOnRtmpDisconnect
           && _alsoRtmpRetryCount < Math.Max(0, MaxRtmpRepublishAttempts)
           && IsRetryableExit(exitCode, _alsoRtmpRetryCount, _alsoDelivered)
           && _alsoConfig is not null
           // A relaunch would overwrite the vertical recording.
           && !VerticalRecording.IsRecordingLane(_alsoConfig)
           && _resolvedFfmpegPath is not null
           && (_alsoConfig.InputKind != CaptureInputKind.WindowsCapture || _captureSession is not null);

    private async Task<(Process process, Task<int> exited)> LaunchAlsoLaneAsync(
        StreamConfig primary,
        string resolvedFfmpeg,
        CancellationToken sessionToken,
        int _)
    {
        var also = DualOutput.BuildAlsoLaneConfig(WithLaunchedRecording(primary), Vertical);
        also.ResolvedFfmpegEncoder = primary.ResolvedFfmpegEncoder;
        if (primary.InputKind == CaptureInputKind.WindowsCapture)
        {
            var bridge = _captureBridge
                ?? throw new InvalidOperationException("Also send to requires an active capture bridge.");
            if (!bridge.PublishesVertical
                || string.IsNullOrWhiteSpace(bridge.VerticalVideoPipePath)
                || string.IsNullOrWhiteSpace(bridge.VerticalAudioPipePath))
            {
                throw new InvalidOperationException("Also send to requires vertical publish pipes on the capture bridge.");
            }

            also.CaptureVideoPipePath = bridge.VerticalVideoPipePath;
            also.CaptureAudioPipePath = bridge.VerticalAudioPipePath;
        }

        _alsoConfig = CloneConfig(also);
        _alsoStreamKey = also.StreamKey;
        if (!VerticalRecording.IsRecordingLane(also))
        {
            return await LaunchAlsoPublisherAsync(also, resolvedFfmpeg, sessionToken).ConfigureAwait(false);
        }

        LastVerticalRecordingPath = also.LocalRecordingPath;
        try
        {
            VerticalRecording.PrepareFolder(also.LocalRecordingPath!);
            var launched = await LaunchAlsoPublisherAsync(also, resolvedFfmpeg, sessionToken).ConfigureAwait(false);
            _captureBridge?.WatchVerticalWrites(VerticalStallLimit, () =>
            {
                // Ending a stuck recorder releases the shared pumps. The exit observer fails only this lane.
                _verticalStalled = true;
                launched.process.Kill(entireProcessTree: true);
            });
            return launched;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Keep the failure on this lane: the exit observer marks only it as failed.
            _verticalStartFailed = true;
            LastAlsoStderrRedacted = DiagnosticRedactor.RedactException(ex, SessionSecrets(primary));
            return (new Process(), Task.FromResult(-1));
        }
    }

    private bool _verticalStartFailed;
    private volatile bool _verticalStalled;

    /// <summary>How long the vertical recorder may block a write. FFmpeg can pause one input for several seconds while probing.</summary>
    internal TimeSpan VerticalStallLimit { get; set; } = TimeSpan.FromSeconds(15);

    /// <summary>File used by the latest vertical recording.</summary>
    public string? LastVerticalRecordingPath { get; private set; }

    private void NoteVerticalRecordingOutcome(bool finishedCleanly)
    {
        if (VerticalRecording.IsRecordingLane(_alsoConfig) && !_verticalStartFailed)
        {
            var path = _alsoConfig!.LocalRecordingPath!;
            Lanes.Also?.SetRecordingNote(
                VerticalRecording.DescribeOutcome(path, finishedCleanly, VerticalRecording.HasContent(path)));
        }
    }

    private async Task<(Process process, Task<int> exited)> LaunchAlsoPublisherAsync(
        StreamConfig config,
        string resolvedFfmpeg,
        CancellationToken sessionToken)
    {
        Process? candidate = null;
        try
        {
            sessionToken.ThrowIfCancellationRequested();
            var argumentList = FfmpegCommandBuilder.BuildArgumentList(config);
            _alsoDelivered = false;
            _alsoLaunchedEncoder = config.ResolvedFfmpegEncoder;
            _alsoLaunchArgumentsRedacted = FfmpegCommandBuilder.BuildDiagnosticSummary(config);
            PublishLaunchArgumentsRedacted();

            var startInfo = new ProcessStartInfo
            {
                FileName = resolvedFfmpeg,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            foreach (var argument in argumentList)
            {
                startInfo.ArgumentList.Add(argument);
            }

            candidate = _processFactory(startInfo);
            candidate.EnableRaisingEvents = true;
            var exitedTcs = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
            var started = candidate;
            started.Exited += (_, _) =>
            {
                try { exitedTcs.TrySetResult(started.ExitCode); }
                catch { exitedTcs.TrySetResult(-1); }
            };

            if (!started.Start())
            {
                throw new InvalidOperationException("Also-send-to FFmpeg process failed to start.");
            }

            if (started.StartInfo.RedirectStandardOutput)
            {
                var (parser, ended) = BeginVerticalEncoder();
                parser.ProgressUpdated += snapshot => { if (snapshot.Frame > 0) _alsoDelivered = true; };
                _alsoStdoutDrainTask = DedicatedThread.Run(() => DrainAlsoStdout(started, parser, ended));
            }

            if (started.StartInfo.RedirectStandardError)
            {
                var streamKey = config.StreamKey;
                _alsoStderrDrainTask = DedicatedThread.Run(() => DrainAlsoStderr(started, streamKey));
            }

            var owned = started;
            candidate = null;
            return (owned, WatchForStall(config, owned, exitedTcs.Task, vertical: true));
        }
        catch
        {
            if (candidate is not null)
            {
                await CleanupAlsoProcessAsync(candidate, config.StreamKey).ConfigureAwait(false);
            }

            throw;
        }
    }

    private static void DrainAlsoStdout(Process process, FfmpegProgressParser parser, Action ended)
    {
        var remainder = string.Empty;
        var buffer = new char[1024];
        try
        {
            var reader = process.StandardOutput;
            while (true)
            {
                var read = reader.Read(buffer, 0, buffer.Length);
                if (read <= 0)
                {
                    break;
                }

                parser.IngestChunk(ref remainder, new string(buffer, 0, read));
                if (remainder.Length > MaxStderrCaptureChars) remainder = string.Empty;
            }

            if (remainder.Length > 0)
            {
                parser.IngestLine(remainder);
            }
        }
        catch
        {
            // Drain is best-effort; unexpected exits must not crash the service.
        }
        finally
        {
            ended();
        }
    }

    private void DrainAlsoStderr(Process process, string streamKey)
    {
        var buffer = new char[1024];
        var capture = new StringBuilder();
        try
        {
            var reader = process.StandardError;
            while (true)
            {
                var read = reader.Read(buffer, 0, buffer.Length);
                if (read <= 0)
                {
                    break;
                }

                if (capture.Length < MaxStderrCaptureChars)
                {
                    var chunk = new string(buffer, 0, read);
                    var remaining = MaxStderrCaptureChars - capture.Length;
                    capture.Append(chunk.AsSpan(0, Math.Min(remaining, chunk.Length)));
                }
            }
        }
        catch
        {
            // Best-effort.
        }
        finally
        {
            // Also-lane stderr stays off the primary LastStderrRedacted path so a
            // second-destination secret cannot mix into the landscape diagnostics.
            LastAlsoStderrRedacted = DiagnosticRedactor.Redact(capture.ToString(), SessionSecrets(streamKey));
        }
    }

    private async Task ObserveAlsoExitAsync(Process process, Task<int> exited, int generation, string streamKey)
    {
        try
        {
            var observed = Stopwatch.GetTimestamp();
            var code = await exited.ConfigureAwait(false);
            var uptime = Stopwatch.GetElapsedTime(observed);
            if (Volatile.Read(ref _generation) != generation)
            {
                return;
            }

            await AwaitAlsoDrainsAsync(DrainDeadline).ConfigureAwait(false);

            var attemptRepublish = false;
            StreamConfig? republishConfig = null;
            string? republishFfmpeg = null;
            var primaryStillActive = false;

            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (Volatile.Read(ref _generation) != generation)
                {
                    return;
                }

                if (!ReferenceEquals(_alsoProcess, process))
                {
                    return;
                }

                _alsoProcess = null;
                try { process.Dispose(); } catch { /* ignore */ }
                primaryStillActive = IsPrimaryLaneActive();
                if (code != 0 && !_verticalStartFailed && !_verticalStalled
                    && ShouldFallBackAfterExit(_alsoConfig, _alsoLaunchedEncoder, code, LastAlsoStderrRedacted))
                {
                    var fallbackConfig = _alsoConfig!;
                    var fallbackFfmpeg = _resolvedFfmpegPath!;
                    FallBackAfterExit(fallbackConfig, _alsoLaunchedEncoder!, code);
                    if (VerticalRecording.IsRecordingLane(fallbackConfig))
                    {
                        // The encoder never opened. A new name still keeps anything already written.
                        fallbackConfig.LocalRecordingPath =
                            VerticalRecording.NewFilePath(
                                _recordingPaths is [.., var launched] ? launched : fallbackConfig.LocalRecordingPath,
                                DateTime.Now);
                        LastVerticalRecordingPath = fallbackConfig.LocalRecordingPath;
                    }

                    Lanes.Also?.SetStatus(StreamStatus.Reconnecting);
                    PublishAggregateStatus();
                    _ = Task.Run(() => RelaunchWithFallbackAsync(
                        true, fallbackConfig, fallbackFfmpeg, generation, streamKey, code));
                    return;
                }

                NoteVerticalRecordingOutcome(code == 0);

                if (code == 0)
                {
                    Lanes.Also?.Reset(StreamStatus.Stopped);
                    if (!primaryStillActive)
                    {
                        await CleanupCaptureAsync().ConfigureAwait(false);
                        ClearSessionLaunchState();
                        SetStatus(StreamStatus.Stopped);
                    }
                    else
                    {
                        PublishAggregateStatus();
                    }

                    return;
                }

                _alsoRtmpRetryCount = RetriesUsed(_alsoRtmpRetryCount, _alsoDelivered, uptime);
                if (ShouldAttemptAlsoRtmpRepublish(code))
                {
                    republishConfig = _alsoConfig;
                    republishFfmpeg = _resolvedFfmpegPath;
                    attemptRepublish = republishConfig is not null && republishFfmpeg is not null;
                    if (attemptRepublish)
                    {
                        Lanes.Also?.SetStatus(StreamStatus.Reconnecting);
                        PublishAggregateStatus();
                    }
                }

                if (!attemptRepublish)
                {
                    var failure = _verticalStartFailed
                        ? VerticalRecording.StartFailedMessage
                        : _verticalStalled
                        ? VerticalRecording.StalledMessage
                        : DiagnosticRedactor.Redact(FfmpegExitMessage.Describe(code), SessionSecrets(streamKey));
                    Lanes.Also?.SetFailed(failure);
                    if (!primaryStillActive)
                    {
                        LastFailure = failure;
                        await CleanupCaptureAsync().ConfigureAwait(false);
                        ClearSessionLaunchState();
                        SetStatus(StreamStatus.Failed);
                    }
                    else
                    {
                        PublishAggregateStatus();
                    }
                }
            }
            finally
            {
                try { _gate.Release(); } catch (ObjectDisposedException) { /* ignore */ }
            }

            if (!attemptRepublish || republishConfig is null || republishFfmpeg is null)
            {
                return;
            }

            var remaining = Math.Max(0, MaxRtmpRepublishAttempts) - _alsoRtmpRetryCount;
            if (remaining <= 0)
            {
                return;
            }

            try
            {
                var sessionToken = _sessionCts?.Token ?? CancellationToken.None;
                await RepublishRetry.RunAsync(
                    remaining,
                    async (_, _) =>
                    {
                        _alsoRtmpRetryCount++;
                        await RepublishAlsoAfterDisconnectAsync(
                                republishConfig,
                                republishFfmpeg,
                                generation,
                                streamKey)
                            .ConfigureAwait(false);
                    },
                    sessionToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Stop canceled the session.
            }
            catch (Exception ex)
            {
                if (Volatile.Read(ref _generation) != generation)
                {
                    return;
                }

                await MarkAlsoRepublishFailedAsync(generation, streamKey, code, ex).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            if (Volatile.Read(ref _generation) != generation)
            {
                return;
            }

            Lanes.Also?.SetFailed(DiagnosticRedactor.RedactException(ex, SessionSecrets(streamKey)));
            PublishAggregateStatus();
        }
    }

    private async Task RepublishAlsoAfterDisconnectAsync(
        StreamConfig config,
        string resolvedFfmpeg,
        int generation,
        string streamKey,
        bool immediate = false)
    {
        (Process process, Task<int> exited)? relaunch = null;
        try
        {
            if (Volatile.Read(ref _generation) != generation)
            {
                return;
            }

            var sessionToken = _sessionCts?.Token ?? CancellationToken.None;
            sessionToken.ThrowIfCancellationRequested();

            if (!immediate)
            {
                await WaitBeforeRepublishAsync(_alsoRtmpRetryCount, sessionToken).ConfigureAwait(false);
            }

            ThrowIfPrivacyEnding();

            // Dual-output: do not recreate the shared capture bridge — that would kill the primary lane.
            // The old vertical pipes cannot accept a second client.
            ReopenVerticalPipes(config);
            relaunch = await LaunchAlsoPublisherAsync(config, resolvedFfmpeg, sessionToken).ConfigureAwait(false);
            if (VerticalRecording.IsRecordingLane(config))
            {
                var recorder = relaunch.Value.process;
                _captureBridge?.WatchVerticalWrites(VerticalStallLimit, () =>
                {
                    _verticalStalled = true;
                    recorder.Kill(entireProcessTree: true);
                });
            }

            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (Volatile.Read(ref _generation) != generation)
                {
                    await CleanupAlsoProcessAsync(relaunch.Value.process, streamKey).ConfigureAwait(false);
                    return;
                }

                _alsoProcess = relaunch.Value.process;
                _alsoStreamKey = config.StreamKey;
                Lanes.Also?.SetStatus(StreamStatus.Running);
                PublishAggregateStatus();
                _ = ObserveAlsoExitAsync(relaunch.Value.process, relaunch.Value.exited, generation, config.StreamKey);
                relaunch = null;
            }
            finally
            {
                try { _gate.Release(); } catch (ObjectDisposedException) { /* ignore */ }
            }
        }
        catch (Exception republishEx)
        {
            if (relaunch is not null)
            {
                await CleanupAlsoProcessAsync(relaunch.Value.process, streamKey).ConfigureAwait(false);
            }

            if (republishEx is OperationCanceledException)
            {
                throw;
            }

            if (Volatile.Read(ref _generation) != generation)
            {
                return;
            }

            throw;
        }
    }

    private async Task MarkAlsoRepublishFailedAsync(
        int generation,
        string streamKey,
        int disconnectCode,
        Exception ex)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (Volatile.Read(ref _generation) != generation)
            {
                return;
            }

            var failure = DiagnosticRedactor.Redact(
                FfmpegExitMessage.Describe(disconnectCode) + " Also-send-to republish failed: " + ex.Message,
                SessionSecrets(streamKey));
            Lanes.Also?.SetFailed(failure);
            if (!IsPrimaryLaneActive())
            {
                LastFailure = failure;
                await CleanupCaptureAsync().ConfigureAwait(false);
                ClearSessionLaunchState();
                SetStatus(StreamStatus.Failed);
            }
            else
            {
                PublishAggregateStatus();
            }
        }
        finally
        {
            try { _gate.Release(); } catch (ObjectDisposedException) { /* ignore */ }
        }
    }

    private async Task CleanupAlsoProcessAsync(Process? process, string? secret)
    {
        _ = secret;
        if (process is null)
        {
            await AwaitAlsoDrainsAsync(DrainDeadline).ConfigureAwait(false);
            return;
        }

        var finishedCleanly = false;
        try
        {
            if (IsProcessAlive(process))
            {
                try
                {
                    if (process.StartInfo.RedirectStandardInput)
                    {
                        await process.StandardInput.WriteAsync('q').ConfigureAwait(false);
                        await process.StandardInput.FlushAsync().ConfigureAwait(false);
                    }
                }
                catch
                {
                    // Graceful quit is best-effort.
                }

                // Closing the capture pipes and 'q' both let FFmpeg finish the MP4.
                if (await WaitForExitBoundedAsync(process, GracefulQuitDeadline).ConfigureAwait(false))
                {
                    finishedCleanly = ExitedCleanly(process);
                }
                else
                {
                    try { process.Kill(entireProcessTree: true); } catch { /* ignore */ }
                    await WaitForExitBoundedAsync(process, ForcedExitDeadline).ConfigureAwait(false);
                }
            }
            else
            {
                finishedCleanly = ExitedCleanly(process);
            }
        }
        finally
        {
            NoteVerticalRecordingOutcome(finishedCleanly);
            await AwaitAlsoDrainsAsync(DrainDeadline).ConfigureAwait(false);
            try { process.Dispose(); } catch { /* ignore */ }
            _alsoStdoutDrainTask = null;
            _alsoStderrDrainTask = null;
        }
    }

    private static bool ExitedCleanly(Process process)
    {
        try
        {
            return process.ExitCode == 0;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private async Task AwaitAlsoDrainsAsync(TimeSpan budget)
    {
        var drains = new List<Task>(2);
        if (_alsoStdoutDrainTask is not null) drains.Add(_alsoStdoutDrainTask);
        if (_alsoStderrDrainTask is not null) drains.Add(_alsoStderrDrainTask);
        if (drains.Count == 0)
        {
            return;
        }

        var all = Task.WhenAll(drains);
        var completed = await Task.WhenAny(all, Task.Delay(budget)).ConfigureAwait(false);
        if (completed != all)
        {
            return;
        }

        try { await all.ConfigureAwait(false); } catch { /* ignore */ }
    }

    private static StreamConfig CloneConfig(StreamConfig config) => new()
    {
        ServerUrl = config.ServerUrl,
        StreamKey = config.StreamKey,
        Encoder = config.Encoder,
        ResolvedFfmpegEncoder = config.ResolvedFfmpegEncoder,
        CompositionMode = config.CompositionMode,
        BitrateKbps = config.BitrateKbps,
        InputKind = config.InputKind,
        CaptureSourceDisplayName = config.CaptureSourceDisplayName,
        MicrophoneDeviceId = config.MicrophoneDeviceId,
        LoopbackDeviceId = config.LoopbackDeviceId,
        CaptureWidth = config.CaptureWidth,
        CaptureHeight = config.CaptureHeight,
        CaptureFrameRate = config.CaptureFrameRate,
        CaptureVideoPipePath = config.CaptureVideoPipePath,
        CaptureAudioPipePath = config.CaptureAudioPipePath,
        Destination = config.Destination,
        Platform = config.Platform,
        TlsVerify = config.TlsVerify,
        TlsCaFilePath = config.TlsCaFilePath,
        RecordLocally = config.RecordLocally,
        LocalRecordingPath = config.LocalRecordingPath,
        AlsoSendTo = config.AlsoSendTo,
        AlsoServerUrl = config.AlsoServerUrl,
        AlsoStreamKey = config.AlsoStreamKey,
        PublishCanvas = config.PublishCanvas,
        ReplayBufferEnabled = config.ReplayBufferEnabled,
        ReplayBufferSeconds = config.ReplayBufferSeconds,
        VirtualCameraEnabled = config.VirtualCameraEnabled,
        StudioModeEnabled = config.StudioModeEnabled,
        StudioTransition = config.StudioTransition,
        HotkeyGoLive = config.HotkeyGoLive,
        HotkeyStop = config.HotkeyStop,
        HotkeyMute = config.HotkeyMute,
        HotkeyLayoutSwitch = config.HotkeyLayoutSwitch,
        HotkeySaveReplay = config.HotkeySaveReplay,
        HotkeyTake = config.HotkeyTake
    };

    private bool _previewOutputsAttached;
    private byte[]? _previewOutputsBuffer;

    private void ApplyReplayStudioOutputs(StreamConfig config)
    {
        if (config.ReplayBufferEnabled)
        {
            Replay.Enable(config.ReplayBufferSeconds);
        }
        else
        {
            Replay.Disable();
        }

        if (config.VirtualCameraEnabled)
        {
            VirtualCamera.Enable();
            _ = VirtualCamera.TryStart(out _);
        }
        else
        {
            VirtualCamera.Disable();
        }

        Studio.Transition = config.StudioTransition;
        if (config.StudioModeEnabled)
        {
            Studio.Enable();
        }
        else
        {
            Studio.Disable();
        }
    }

    // Internal so tools/engine-perf can drive the real output handler without FFmpeg.
    internal void AttachPreviewOutputs()
    {
        if (_previewOutputsAttached)
        {
            return;
        }

        Preview.Changed += OnPreviewFrameForOutputs;
        _previewOutputsAttached = true;
    }

    private void DetachPreviewOutputs()
    {
        if (!_previewOutputsAttached)
        {
            return;
        }

        Preview.Changed -= OnPreviewFrameForOutputs;
        _previewOutputsAttached = false;
        Interlocked.Exchange(ref _previewOutputsBuffer, null);
    }

    private void OnPreviewFrameForOutputs()
    {
        // Frames from the preview before going live never reach replay or other outputs.
        if (_previewSession is not null || _captureSession?.PreviewPump is not null)
        {
            return;
        }

        if (!Replay.IsEnabled && VirtualCamera.Status != VirtualCameraOutputStatus.Running && !Studio.IsEnabled)
        {
            return;
        }

        // Read before copying so a frame from before Privacy off is never admitted.
        var replayEpoch = Replay.Epoch;

        // Each call owns the buffer it takes, so overlapping calls never share one.
        // All three consumers copy or encode it before returning.
        var buffer = Interlocked.Exchange(ref _previewOutputsBuffer, null) ?? Array.Empty<byte>();
        try
        {
            if (!Preview.TryCopyLatest(buffer, out var width, out var height))
            {
                if (width <= 0 || height <= 0)
                {
                    return;
                }

                buffer = new byte[width * height * 4];
                if (!Preview.TryCopyLatest(buffer, out width, out height))
                {
                    return;
                }
            }

            var bgra = buffer.AsSpan(0, width * height * 4);
            var fps = _activeConfig?.CaptureFrameRate > 0 ? _activeConfig.CaptureFrameRate : 30.0;
            Replay.QueueFrame(bgra, width, height, TimeSpan.FromSeconds(1.0 / fps), replayEpoch);
            VirtualCamera.PushFrame(bgra);
            if (Studio.IsEnabled)
            {
                Studio.StagePreviewFrame(bgra, width, height);
            }
        }
        finally
        {
            if (buffer.Length > 0 && _previewOutputsAttached)
            {
                Interlocked.Exchange(ref _previewOutputsBuffer, buffer);
            }
        }
    }

    private void DrainStdout(Process process)
    {
        var remainder = string.Empty;
        var buffer = new char[1024];
        try
        {
            var reader = process.StandardOutput;
            while (true)
            {
                var read = reader.Read(buffer, 0, buffer.Length);
                if (read <= 0)
                {
                    break;
                }

                _progressParser.IngestChunk(ref remainder, new string(buffer, 0, read));
            }

            if (remainder.Length > 0)
            {
                _progressParser.IngestLine(remainder);
            }
        }
        catch
        {
            // Drain is best-effort; unexpected exits must not crash the service.
        }
    }

    private void DrainStderr(Process process, string streamKey)
    {
        var buffer = new char[1024];
        try
        {
            var reader = process.StandardError;
            while (true)
            {
                var read = reader.Read(buffer, 0, buffer.Length);
                if (read <= 0)
                {
                    break;
                }

                var chunk = new string(buffer, 0, read);
                lock (_stderrGate)
                {
                    if (_stderrCapture.Length < MaxStderrCaptureChars)
                    {
                        var remaining = MaxStderrCaptureChars - _stderrCapture.Length;
                        _stderrCapture.Append(chunk.AsSpan(0, Math.Min(remaining, chunk.Length)));
                    }
                }
            }
        }
        catch
        {
            // Best-effort.
        }
        finally
        {
            PublishStderr(streamKey);
        }
    }

    private void PublishStderr(string? streamKey)
    {
        string raw;
        lock (_stderrGate)
        {
            raw = _stderrCapture.ToString();
        }

        LastStderrRedacted = DiagnosticRedactor.Redact(raw, SessionSecrets(streamKey));
    }

    private async Task CleanupProcessAsync(Process? process, string? secret)
    {
        if (process is null)
        {
            await AwaitDrainsAsync(DrainDeadline).ConfigureAwait(false);
            // No session secret means a prior Stop/exit already published a key-masked
            // LastStderrRedacted. Republishing with null would re-redact raw capture and
            // leak any key that only DiagnosticRedactor sees when streamKey is provided.
            if (secret is not null)
            {
                PublishStderr(secret);
            }

            return;
        }

        try
        {
            if (IsProcessAlive(process))
            {
                try
                {
                    if (process.StartInfo.RedirectStandardInput)
                    {
                        await process.StandardInput.WriteAsync('q').ConfigureAwait(false);
                        await process.StandardInput.FlushAsync().ConfigureAwait(false);
                    }
                }
                catch
                {
                    // Graceful quit is best-effort.
                }

                if (!await WaitForExitBoundedAsync(process, GracefulQuitDeadline).ConfigureAwait(false))
                {
                    try { process.Kill(entireProcessTree: true); } catch { /* ignore */ }
                    await WaitForExitBoundedAsync(process, ForcedExitDeadline).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            await AwaitDrainsAsync(DrainDeadline).ConfigureAwait(false);
            PublishStderr(secret);
            try { process.Dispose(); } catch { /* ignore */ }
            _stdoutDrainTask = null;
            _stderrDrainTask = null;
        }
    }

    private async Task AwaitDrainsAsync(TimeSpan budget)
    {
        var drains = new List<Task>(2);
        if (_stdoutDrainTask is not null) drains.Add(_stdoutDrainTask);
        if (_stderrDrainTask is not null) drains.Add(_stderrDrainTask);
        if (drains.Count == 0)
        {
            return;
        }

        var all = Task.WhenAll(drains);
        var completed = await Task.WhenAny(all, Task.Delay(budget)).ConfigureAwait(false);
        if (completed != all)
        {
            return;
        }

        try { await all.ConfigureAwait(false); } catch { /* ignore */ }
    }

    private static async Task<bool> WaitForExitBoundedAsync(Process process, TimeSpan budget)
    {
        using var timeout = new CancellationTokenSource(budget);
        try
        {
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    private static bool IsProcessAlive(Process process)
    {
        try
        {
            return !process.HasExited;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private string?[] SessionSecrets(StreamConfig config)
        => FfmpegCommandBuilder.SecretsFor(config);

    private string?[] SessionSecrets(string? streamKey)
    {
        if (_activeConfig is not null)
        {
            var secrets = FfmpegCommandBuilder.SecretsFor(_activeConfig).ToList();
            if (_alsoConfig is not null)
            {
                secrets.AddRange(FfmpegCommandBuilder.SecretsFor(_alsoConfig));
            }
            else if (!string.IsNullOrEmpty(_alsoStreamKey))
            {
                secrets.Add(_alsoStreamKey);
            }

            return secrets.ToArray();
        }

        return [streamKey, _alsoStreamKey];
    }

    private void SetStatus(StreamStatus status)
    {
        Status = status;
        ReportRecorder?.OnStatus(status, LastEncoderSelection?.FfmpegId, _captureSession is not null);
        StatusChanged?.Invoke(status);
    }
}
