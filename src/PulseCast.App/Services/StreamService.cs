using System.Diagnostics;
using System.Text;
using PulseCast.App.Capture;
using PulseCast.App.Capture.Camera;
using PulseCast.App.Models;
using PulseCast.App.Validation;

namespace PulseCast.App.Services;

public sealed class StreamService : IAsyncDisposable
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
    private Process? _process;
    private Process? _alsoProcess;
    private CancellationTokenSource? _sessionCts;
    private Task? _stdoutDrainTask;
    private Task? _stderrDrainTask;
    private Task? _alsoStdoutDrainTask;
    private Task? _alsoStderrDrainTask;
    private string? _sessionStreamKey;
    private string? _alsoStreamKey;
    private int _generation;
    private bool _startInFlight;
    private bool _disposed;
    private readonly StringBuilder _stderrCapture = new();
    private readonly object _stderrGate = new();
    private CaptureSession? _captureSession;
    private CapturePipeBridge? _captureBridge;
    private bool _ownsCaptureSession;
    private StreamConfig? _activeConfig;
    private StreamConfig? _alsoConfig;
    private string? _resolvedFfmpegPath;
    private bool _rtmpRetryUsed;
    private bool _alsoRtmpRetryUsed;

    /// <summary>Shared latest composed frame for the large honest preview (Milestone 2.1).</summary>
    public PreviewFrameSlot Preview { get; } = new();

    /// <summary>Short overlay graph for Milestone 2.2+ (camera / image / text / card).</summary>
    public PreviewLayerGraph Layers { get; } = new();

    /// <summary>UVC webcam / capture card / virtual cam hub (Milestone 3.2).</summary>
    public CameraDeviceHub Cameras { get; }

    public LayoutSession Layouts { get; }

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
    {
        _processFactory = processFactory ?? throw new ArgumentNullException(nameof(processFactory));
        Cameras = cameras ?? throw new ArgumentNullException(nameof(cameras));
        Layouts = new LayoutSession(Layers, Cameras);
        _progressParser.ProgressUpdated += snapshot =>
        {
            LastProgress = snapshot;
            ProgressChanged?.Invoke(snapshot);
        };
    }

    /// <summary>Time to wait for graceful 'q' before forced tree-kill.</summary>
    public TimeSpan GracefulQuitDeadline { get; set; } = DefaultGracefulQuitDeadline;

    /// <summary>Time to wait after Kill(entireProcessTree) before giving up on WaitForExit.</summary>
    public TimeSpan ForcedExitDeadline { get; set; } = DefaultForcedExitDeadline;

    /// <summary>Time budget for final stdout/stderr drain after the child exits.</summary>
    public TimeSpan DrainDeadline { get; set; } = DefaultDrainDeadline;

    /// <summary>
    /// When true (default), attempt one automatic republish after a transient RTMP disconnect
    /// (Winsock abort/reset/refused). Stop still cancels immediately.
    /// </summary>
    public bool AutoRepublishOnRtmpDisconnect { get; set; } = true;

    public string FfmpegPath { get; set; } = "ffmpeg";

    public string LaunchArgumentsRedacted { get; private set; } = string.Empty;

    public string? LastFailure { get; private set; }

    public FfmpegProgressSnapshot? LastProgress { get; private set; }

    /// <summary>Redacted stderr tail captured during the current/last session.</summary>
    public string LastStderrRedacted { get; private set; } = string.Empty;

    public StreamStatus Status { get; private set; } = StreamStatus.Stopped;

    public int Generation => Volatile.Read(ref _generation);

    /// <summary>Last capture bridge copy accounting summary when WindowsCapture was used.</summary>
    public string? LastCaptureBridgeSummary { get; private set; }

    /// <summary>Last explainable encoder selection (Auto/manual + probe).</summary>
    public EncoderSelectionResult? LastEncoderSelection { get; private set; }

    /// <summary>Path of the last pipeline telemetry JSON written on stop (Dev P95/drop evidence).</summary>
    public string? LastTelemetryReportPath { get; private set; }

    /// <summary>When false, unavailable manual HW encoders fail instead of falling back to x264.</summary>
    public bool AllowEncoderFallback { get; set; } = true;

    public event Action<StreamStatus>? StatusChanged;

    public event Action<FfmpegProgressSnapshot>? ProgressChanged;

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

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (_startInFlight || Status is StreamStatus.Starting or StreamStatus.Running or StreamStatus.Reconnecting)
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
                LastFailure =
                    "FFmpeg was not found. Place ffmpeg.exe next to the app, set an absolute FfmpegPath, or add it to PATH. PulseCast never downloads FFmpeg.";
                SetStatus(StreamStatus.Failed);
                return;
            }

            // Keep the caller's FfmpegPath setting (e.g. bare "ffmpeg"); use resolved path only for launch.
            _startInFlight = true;
            LastFailure = null;
            LastProgress = null;
            LastStderrRedacted = string.Empty;
            LastCaptureBridgeSummary = null;
            LastEncoderSelection = null;
            _sessionStreamKey = config.StreamKey;
            _activeConfig = CloneConfig(config);
            _resolvedFfmpegPath = resolvedFfmpeg;
            _rtmpRetryUsed = false;
            _alsoRtmpRetryUsed = false;
            _alsoConfig = null;
            _alsoStreamKey = null;
            PrepareLanes(config);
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

                // Resolve encoder before capture so a failed probe never spins up WGC/WASAPI.
                if (!await ResolveEncoderAsync(config, resolvedFfmpeg, sessionToken).ConfigureAwait(false))
                {
                    ClearSessionLaunchState();
                    return;
                }

                if (_activeConfig is not null)
                {
                    _activeConfig.ResolvedFfmpegEncoder = config.ResolvedFfmpegEncoder;
                    _activeConfig.CompositionMode = config.CompositionMode;
                    _activeConfig.Encoder = config.Encoder;
                }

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

                launched = await LaunchPublisherWithOptionalHwFallbackAsync(
                        config,
                        resolvedFfmpeg,
                        sessionToken,
                        generation)
                    .ConfigureAwait(false);
                _process = launched.Value.process;
                Lanes.Primary.SetStatus(StreamStatus.Running);

                if (config.HasAlsoSendTo)
                {
                    alsoLaunched = await LaunchAlsoLaneAsync(config, resolvedFfmpeg, sessionToken, generation)
                        .ConfigureAwait(false);
                    _alsoProcess = alsoLaunched.Value.process;
                    Lanes.Also?.SetStatus(StreamStatus.Running);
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
                await CleanupCaptureAsync().ConfigureAwait(false);
                await CleanupAlsoProcessAsync(alsoLaunched?.process, config.AlsoStreamKey).ConfigureAwait(false);
                await CleanupProcessAsync(launched?.process, config.StreamKey).ConfigureAwait(false);
                ClearSessionLaunchState();
                if (Volatile.Read(ref _generation) == generation)
                {
                    LastFailure = "Start was canceled.";
                    Lanes.ResetAllStopped();
                    SetStatus(StreamStatus.Stopped);
                }
            }
            catch (Exception ex)
            {
                await CleanupCaptureAsync().ConfigureAwait(false);
                await CleanupAlsoProcessAsync(alsoLaunched?.process, config.AlsoStreamKey).ConfigureAwait(false);
                await CleanupProcessAsync(launched?.process, config.StreamKey).ConfigureAwait(false);
                ClearSessionLaunchState();
                if (Volatile.Read(ref _generation) == generation)
                {
                    LastFailure = DiagnosticRedactor.RedactException(ex, config.StreamKey);
                    Lanes.Primary.SetFailed(LastFailure ?? "Start failed.");
                    Lanes.Also?.SetFailed(LastFailure ?? "Start failed.");
                    SetStatus(StreamStatus.Failed);
                }
            }
        }
        finally
        {
            _startInFlight = false;
            try { _gate.Release(); } catch (ObjectDisposedException) { /* dispose raced */ }
        }
    }

    /// <summary>Immediate privacy-off: flush capture queues, stop admitting samples, clear preview.</summary>
    public void PrivacyOff()
    {
        // Preview cover first so the UI never shows a stale composite after the click.
        Preview.ShowPrivacyCover();
        VerticalPreview.ShowPrivacyCover();
        _captureSession?.PrivacyOff();
        LastCaptureBridgeSummary = _captureSession?.Copies.SummarizeWith(_captureBridge?.Compositor.Telemetry);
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

    private void PrepareLanes(StreamConfig config)
    {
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

    private async Task AttachCaptureAsync(
        StreamConfig config,
        CaptureSession captureSession,
        bool ownsCaptureSession,
        CancellationToken sessionToken)
    {
        _captureSession = captureSession;
        _ownsCaptureSession = ownsCaptureSession;

        var width = BgraScaler.EvenFloor(
            config.CaptureWidth > 0 ? config.CaptureWidth : Math.Max(2, captureSession.Video?.Width ?? 1280));
        var height = BgraScaler.EvenFloor(
            config.CaptureHeight > 0 ? config.CaptureHeight : Math.Max(2, captureSession.Video?.Height ?? 720));
        config.CaptureWidth = width;
        config.CaptureHeight = height;

        var frameRate = config.CaptureFrameRate > 0 ? config.CaptureFrameRate : 30;
        Preview.ClearPrivacyCover();
        VerticalPreview.ClearPrivacyCover();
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
        bridge.BeginAccept();
        config.CaptureVideoPipePath = bridge.VideoPipePath;
        config.CaptureAudioPipePath = bridge.AudioPipePath;
        _captureBridge = bridge;

        captureSession.CaptureFaulted += OnCaptureFaulted;
        await captureSession.StartAsync(sessionToken).ConfigureAwait(false);
    }

    private void OnCaptureFaulted()
    {
        LastFailure = _captureSession?.LastFailure ?? "Capture source closed or audio device lost.";
        LastCaptureBridgeSummary = _captureSession?.Copies.SummarizeWith(_captureBridge?.Compositor.Telemetry);
        SetStatus(StreamStatus.Failed);
        var failureMessage = LastFailure;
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
        var bridge = _captureBridge;
        _captureBridge = null;
        var session = _captureSession;
        var owns = _ownsCaptureSession;
        _captureSession = null;
        _ownsCaptureSession = false;
        Preview.ResetIdle();
        VerticalPreview.ResetIdle();

        if (session is not null)
        {
            session.CaptureFaulted -= OnCaptureFaulted;
            LastCaptureBridgeSummary = session.Copies.SummarizeWith(bridge?.Compositor.Telemetry);
            try
            {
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

        if (bridge is not null)
        {
            try { await bridge.DisposeAsync().ConfigureAwait(false); } catch { /* ignore */ }
        }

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
        Layouts.DetachCameras();
        Cameras.Dispose();
        _gate.Dispose();
    }

    private async Task ObserveExitAsync(Process process, Task<int> exited, int generation, string streamKey)
    {
        try
        {
            var code = await exited.ConfigureAwait(false);
            if (Volatile.Read(ref _generation) != generation)
            {
                return;
            }

            await AwaitDrainsAsync(DrainDeadline).ConfigureAwait(false);
            PublishStderr(streamKey);

            var attemptRepublish = false;
            StreamConfig? republishConfig = null;
            string? republishFfmpeg = null;
            var alsoStillActive = false;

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
                alsoStillActive = IsAlsoLaneActive();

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

                if (ShouldAttemptRtmpRepublish(code))
                {
                    // Mark retry + reconnecting under the gate, then release so Stop can cancel
                    // while pipes/process relaunch (must not hold _gate across connect wait).
                    _rtmpRetryUsed = true;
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
                    LastFailure = DiagnosticRedactor.Redact(FfmpegExitMessage.Describe(code), streamKey);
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

            await RepublishAfterDisconnectAsync(republishConfig, republishFfmpeg, generation, streamKey, code)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            if (Volatile.Read(ref _generation) != generation)
            {
                return;
            }

            LastFailure = DiagnosticRedactor.RedactException(ex, streamKey);
            Lanes.Primary.SetFailed(LastFailure ?? "Primary destination failed.");
            PublishAggregateStatus();
        }
    }

    private async Task RepublishAfterDisconnectAsync(
        StreamConfig config,
        string resolvedFfmpeg,
        int generation,
        string streamKey,
        int disconnectCode)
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

            lock (_stderrGate)
            {
                _stderrCapture.Clear();
            }

            LastProgress = null;
            LastStderrRedacted = string.Empty;

            if (config.InputKind == CaptureInputKind.WindowsCapture)
            {
                // Dual output shares one bridge; recreating it would kill the also-send-to lane.
                if (!IsAlsoLaneActive())
                {
                    await RecreateCaptureBridgeAsync(config, generation).ConfigureAwait(false);
                }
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

            if (Volatile.Read(ref _generation) != generation)
            {
                return;
            }

            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (Volatile.Read(ref _generation) != generation)
                {
                    return;
                }

                LastFailure = DiagnosticRedactor.Redact(
                    FfmpegExitMessage.Describe(disconnectCode) + " Republish failed: " + republishEx.Message,
                    streamKey);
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
    }

    private bool ShouldAttemptRtmpRepublish(int exitCode)
        => AutoRepublishOnRtmpDisconnect
           && !_rtmpRetryUsed
           && FfmpegExitMessage.IsTransientRtmpDisconnect(exitCode)
           && _activeConfig is not null
           && _resolvedFfmpegPath is not null
           && (_activeConfig.InputKind != CaptureInputKind.WindowsCapture || _captureSession is not null);

    private bool ShouldAttemptAlsoRtmpRepublish(int exitCode)
        => AutoRepublishOnRtmpDisconnect
           && !_alsoRtmpRetryUsed
           && FfmpegExitMessage.IsTransientRtmpDisconnect(exitCode)
           && _alsoConfig is not null
           && _resolvedFfmpegPath is not null
           && (_alsoConfig.InputKind != CaptureInputKind.WindowsCapture || _captureSession is not null);

    private async Task<bool> ResolveEncoderAsync(
        StreamConfig config,
        string resolvedFfmpeg,
        CancellationToken sessionToken)
    {
        if (string.IsNullOrWhiteSpace(config.ResolvedFfmpegEncoder))
        {
            config.Encoder = EncoderLabels.NormalizeSaved(config.Encoder);
            var probe = new FfmpegProbe();
            // -encoders alone is not enough: runtime-verify HW before marking Available.
            var probeResult = await probe
                .ProbeAsync(resolvedFfmpeg, sessionToken, verifyHardwareRuntime: true)
                .ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(probeResult.Failure))
            {
                LastFailure = probeResult.Failure;
                SetStatus(StreamStatus.Failed);
                return false;
            }

            var selection = EncoderSelectionPolicy.Select(
                config.Encoder,
                probeResult,
                AllowEncoderFallback);
            LastEncoderSelection = selection;
            if (string.IsNullOrWhiteSpace(selection.FfmpegId))
            {
                LastFailure = selection.Explanation;
                SetStatus(StreamStatus.Failed);
                return false;
            }

            config.ResolvedFfmpegEncoder = selection.FfmpegId;
            return true;
        }

        LastEncoderSelection = new EncoderSelectionResult(
            config.Encoder,
            config.Encoder,
            config.ResolvedFfmpegEncoder,
            FellBack: false,
            Explanation: "Using pre-resolved FFmpeg encoder id (test or caller override).",
            Array.Empty<EncoderCapability>());
        return true;
    }

    /// <summary>
    /// Launches FFmpeg; if a hardware encoder dies during pipe connect and fallback is allowed,
    /// retries once with libx264 (when libx264 remains available per last selection caps).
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
        catch (Exception ex) when (ShouldRetryLaunchWithX264(config, ex))
        {
            var softOk = LastEncoderSelection?.Capabilities
                .FirstOrDefault(c => string.Equals(c.Label, EncoderLabels.X264, StringComparison.OrdinalIgnoreCase))
                ?.Available
                ?? true; // pre-resolved path: assume soft encode is the documented target

            if (!softOk)
            {
                throw;
            }

            var prior = config.ResolvedFfmpegEncoder ?? config.Encoder;
            config.ResolvedFfmpegEncoder = "libx264";
            if (_activeConfig is not null)
            {
                _activeConfig.ResolvedFfmpegEncoder = "libx264";
            }

            LastEncoderSelection = new EncoderSelectionResult(
                config.Encoder,
                EncoderLabels.X264,
                "libx264",
                FellBack: true,
                Explanation:
                    $"Hardware encode failed at launch ({prior}): {ex.Message}. Falling back to x264 (libx264).",
                LastEncoderSelection?.Capabilities ?? Array.Empty<EncoderCapability>());

            if (config.InputKind == CaptureInputKind.WindowsCapture && _captureSession is not null)
            {
                // StartAsync already holds _gate. RecreateCaptureBridgeAsync waits on that
                // same non-reentrant semaphore so Stop can interrupt a disconnected relaunch.
                // Taking it again here deadlocks: start stays Starting and Stop waits forever.
                await RecreateCaptureBridgeUnderHeldGateAsync(config, generation).ConfigureAwait(false);
            }

            return await LaunchPublisherAsync(config, resolvedFfmpeg, sessionToken).ConfigureAwait(false);
        }
    }

    private bool ShouldRetryLaunchWithX264(StreamConfig config, Exception ex)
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

    private async Task<(Process process, Task<int> exited)> LaunchPublisherAsync(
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
            LaunchArgumentsRedacted = FfmpegCommandBuilder.BuildDiagnosticSummary(config);
            if (LastEncoderSelection is { } enc)
            {
                LaunchArgumentsRedacted += " | encoder=" + enc.SelectedLabel +
                                          " (" + enc.FfmpegId + ")" +
                                          (enc.FellBack ? " fallback" : string.Empty) +
                                          " — " + enc.Explanation;
            }

            if (_captureSession is not null)
            {
                LaunchArgumentsRedacted += " | " + _captureSession.Copies.SummarizeWith(
                    _captureBridge?.Compositor.Telemetry);
            }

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
                _stdoutDrainTask = DrainStdoutAsync(started);
            }

            if (started.StartInfo.RedirectStandardError)
            {
                _stderrDrainTask = DrainStderrAsync(started, config.StreamKey);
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
            return (owned, exitedTcs.Task);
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
            try { await oldBridge.DisposeAsync().ConfigureAwait(false); } catch { /* ignore */ }
        }

        var width = BgraScaler.EvenFloor(
            config.CaptureWidth > 0 ? config.CaptureWidth : Math.Max(2, session.Video?.Width ?? 1280));
        var height = BgraScaler.EvenFloor(
            config.CaptureHeight > 0 ? config.CaptureHeight : Math.Max(2, session.Video?.Height ?? 720));

        var frameRate = config.CaptureFrameRate > 0 ? config.CaptureFrameRate : 30;
        Preview.ClearPrivacyCover();
        VerticalPreview.ClearPrivacyCover();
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
        _sessionStreamKey = null;
        _alsoStreamKey = null;
        _activeConfig = null;
        _alsoConfig = null;
        _resolvedFfmpegPath = null;
        _rtmpRetryUsed = false;
        _alsoRtmpRetryUsed = false;
    }

    private void PublishAggregateStatus()
    {
        SetStatus(Lanes.AggregateStatus);
    }

    private bool IsAlsoLaneActive()
        => _alsoProcess is not null
           && Lanes.Also is not null
           && Lanes.Also.Status is StreamStatus.Starting or StreamStatus.Running or StreamStatus.Reconnecting;

    private bool IsPrimaryLaneActive()
        => _process is not null
           && Lanes.Primary.Status is StreamStatus.Starting or StreamStatus.Running or StreamStatus.Reconnecting;

    private async Task<(Process process, Task<int> exited)> LaunchAlsoLaneAsync(
        StreamConfig primary,
        string resolvedFfmpeg,
        CancellationToken sessionToken,
        int _)
    {
        var also = DualOutput.BuildAlsoLaneConfig(primary, Vertical);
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
        return await LaunchAlsoPublisherAsync(also, resolvedFfmpeg, sessionToken).ConfigureAwait(false);
    }

    private async Task<(Process process, Task<int> exited)> LaunchAlsoPublisherAsync(
        StreamConfig config,
        string resolvedFfmpeg,
        CancellationToken sessionToken)
    {
        Process? candidate = null;
        try
        {
            var argumentList = FfmpegCommandBuilder.BuildArgumentList(config);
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
                _alsoStdoutDrainTask = DrainStdoutAsync(started);
            }

            if (started.StartInfo.RedirectStandardError)
            {
                _alsoStderrDrainTask = DrainStderrAsync(started, config.StreamKey);
            }

            var owned = started;
            candidate = null;
            return (owned, exitedTcs.Task);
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

    private async Task ObserveAlsoExitAsync(Process process, Task<int> exited, int generation, string streamKey)
    {
        try
        {
            var code = await exited.ConfigureAwait(false);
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

                if (ShouldAttemptAlsoRtmpRepublish(code))
                {
                    _alsoRtmpRetryUsed = true;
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
                    var failure = DiagnosticRedactor.Redact(FfmpegExitMessage.Describe(code), streamKey);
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

            await RepublishAlsoAfterDisconnectAsync(republishConfig, republishFfmpeg, generation, streamKey, code)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            if (Volatile.Read(ref _generation) != generation)
            {
                return;
            }

            Lanes.Also?.SetFailed(DiagnosticRedactor.RedactException(ex, streamKey));
            PublishAggregateStatus();
        }
    }

    private async Task RepublishAlsoAfterDisconnectAsync(
        StreamConfig config,
        string resolvedFfmpeg,
        int generation,
        string streamKey,
        int disconnectCode)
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

            // Dual-output: do not recreate the shared capture bridge — that would kill the primary lane.
            relaunch = await LaunchAlsoPublisherAsync(config, resolvedFfmpeg, sessionToken).ConfigureAwait(false);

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

            if (Volatile.Read(ref _generation) != generation)
            {
                return;
            }

            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (Volatile.Read(ref _generation) != generation)
                {
                    return;
                }

                var failure = DiagnosticRedactor.Redact(
                    FfmpegExitMessage.Describe(disconnectCode) + " Also-send-to republish failed: " + republishEx.Message,
                    streamKey);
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
    }

    private async Task CleanupAlsoProcessAsync(Process? process, string? secret)
    {
        if (process is null)
        {
            await AwaitAlsoDrainsAsync(DrainDeadline).ConfigureAwait(false);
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
            await AwaitAlsoDrainsAsync(DrainDeadline).ConfigureAwait(false);
            try { process.Dispose(); } catch { /* ignore */ }
            _alsoStdoutDrainTask = null;
            _alsoStderrDrainTask = null;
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
        RecordLocally = config.RecordLocally,
        LocalRecordingPath = config.LocalRecordingPath,
        AlsoSendTo = config.AlsoSendTo,
        AlsoServerUrl = config.AlsoServerUrl,
        AlsoStreamKey = config.AlsoStreamKey,
        PublishCanvas = config.PublishCanvas
    };

    private async Task DrainStdoutAsync(Process process)
    {
        var remainder = string.Empty;
        var buffer = new char[1024];
        try
        {
            var reader = process.StandardOutput;
            while (true)
            {
                var read = await reader.ReadAsync(buffer.AsMemory(0, buffer.Length)).ConfigureAwait(false);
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

    private async Task DrainStderrAsync(Process process, string streamKey)
    {
        var buffer = new char[1024];
        try
        {
            var reader = process.StandardError;
            while (true)
            {
                var read = await reader.ReadAsync(buffer.AsMemory(0, buffer.Length)).ConfigureAwait(false);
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

        LastStderrRedacted = DiagnosticRedactor.Redact(raw, streamKey);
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

    private void SetStatus(StreamStatus status)
    {
        Status = status;
        StatusChanged?.Invoke(status);
    }
}
