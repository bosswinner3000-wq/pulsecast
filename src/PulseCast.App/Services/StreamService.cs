using System.Diagnostics;
using System.Text;
using PulseCast.App.Capture;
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
    private StreamHealthMonitor _healthMonitor = new();
    private Process? _process;
    private CancellationTokenSource? _sessionCts;
    private Task? _stdoutDrainTask;
    private Task? _stderrDrainTask;
    private string? _sessionStreamKey;
    private int _generation;
    private bool _startInFlight;
    private bool _disposed;
    private readonly StringBuilder _stderrCapture = new();
    private readonly object _stderrGate = new();
    private CaptureSession? _captureSession;
    private CapturePipeBridge? _captureBridge;
    private bool _ownsCaptureSession;
    private StreamConfig? _activeConfig;
    private string? _resolvedFfmpegPath;
    private int _rtmpRetryCount;

    public StreamService()
        : this(info => new Process { StartInfo = info, EnableRaisingEvents = true })
    {
    }

    public StreamService(Func<ProcessStartInfo, Process> processFactory)
    {
        _processFactory = processFactory ?? throw new ArgumentNullException(nameof(processFactory));
        _progressParser.ProgressUpdated += snapshot =>
        {
            LastProgress = snapshot;
            ProgressChanged?.Invoke(snapshot);
            var warning = _healthMonitor.Observe(snapshot);
            if (warning is not null)
            {
                LastHealthWarning = warning;
                HealthChanged?.Invoke(warning);
            }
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
    /// (Winsock abort/reset/refused). Stop still cancels immediately.
    /// </summary>
    public bool AutoRepublishOnRtmpDisconnect { get; set; } = true;

    /// <summary>Max automatic republish attempts per Start session (1.5 reconnect).</summary>
    public int MaxRtmpRepublishAttempts { get; set; } = 3;

    /// <summary>Delay before each republish attempt after the first disconnect.</summary>
    public TimeSpan RepublishBackoff { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>Explainable Auto/manual encoder selection from the last Start (1.4 policy on 1.5 path).</summary>
    public string? LastEncoderSelectionExplanation { get; private set; }

    /// <summary>Last full encoder selection (capabilities + fallback explanation).</summary>
    public EncoderSelectionResult? LastEncoderSelection { get; private set; }

    /// <summary>When false, unavailable manual HW encoders fail instead of falling back to x264.</summary>
    public bool AllowEncoderFallback { get; set; } = true;

    /// <summary>Latest plain-words overload / drop warning while live (1.6).</summary>
    public StreamHealthWarning? LastHealthWarning { get; private set; }

    /// <summary>Post-stream health summary (keys/destinations never included).</summary>
    public string LastPostStreamSummary { get; private set; } = string.Empty;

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

    public event Action<StreamStatus>? StatusChanged;

    public event Action<FfmpegProgressSnapshot>? ProgressChanged;

    public event Action<StreamHealthWarning>? HealthChanged;

    /// <summary>
    /// One-click Video quality step-down. Never called automatically — UI must invoke after a warning.
    /// </summary>
    public StepDownResult ApplyVideoQualityStepDown(int currentBitrateKbps)
    {
        var result = _healthMonitor.ApplyStepDown(
            currentBitrateKbps,
            Validation.StreamConfigValidator.MinBitrateKbps);
        LastHealthWarning = null;
        if (_activeConfig is not null)
        {
            _activeConfig.BitrateKbps = result.NewBitrateKbps;
        }

        return result;
    }

    public string BuildPostStreamSummary() => _healthMonitor.BuildPostStreamSummary();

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
            _sessionStreamKey = config.StreamKey;
            _activeConfig = CloneConfig(config);
            _resolvedFfmpegPath = resolvedFfmpeg;
            _rtmpRetryCount = 0;
            LastEncoderSelectionExplanation = null;
            LastEncoderSelection = null;
            LastHealthWarning = null;
            LastPostStreamSummary = string.Empty;
            var targetFps = config.CaptureFrameRate > 0 ? config.CaptureFrameRate : 30.0;
            _healthMonitor = new StreamHealthMonitor(targetFps);
            lock (_stderrGate)
            {
                _stderrCapture.Clear();
            }

            var generation = Interlocked.Increment(ref _generation);
            _sessionCts?.Dispose();
            _sessionCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var sessionToken = _sessionCts.Token;

            SetStatus(StreamStatus.Starting);

            (Process process, Task<int> exited)? launched = null;
            try
            {
                sessionToken.ThrowIfCancellationRequested();

                if (!await TryResolveEncoderAsync(config, resolvedFfmpeg, sessionToken).ConfigureAwait(false))
                {
                    await CleanupCaptureAsync().ConfigureAwait(false);
                    ClearSessionLaunchState();
                    SetStatus(StreamStatus.Failed);
                    return;
                }

                // Persist resolved encoder on the session clone used for republish.
                _activeConfig!.Encoder = config.Encoder;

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
                SetStatus(StreamStatus.Running);

                _ = ObserveExitAsync(launched.Value.process, launched.Value.exited, generation, config.StreamKey);
            }
            catch (OperationCanceledException)
            {
                await CleanupCaptureAsync().ConfigureAwait(false);
                await CleanupProcessAsync(launched?.process, config.StreamKey).ConfigureAwait(false);
                ClearSessionLaunchState();
                if (Volatile.Read(ref _generation) == generation)
                {
                    LastFailure = "Start was canceled.";
                    SetStatus(StreamStatus.Stopped);
                }
            }
            catch (Exception ex)
            {
                await CleanupCaptureAsync().ConfigureAwait(false);
                await CleanupProcessAsync(launched?.process, config.StreamKey).ConfigureAwait(false);
                ClearSessionLaunchState();
                if (Volatile.Read(ref _generation) == generation)
                {
                    LastFailure = DiagnosticRedactor.RedactException(ex, config.StreamKey);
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

    /// <summary>Immediate privacy-off: flush capture queues and stop admitting new samples.</summary>
    public void PrivacyOff()
    {
        _captureSession?.PrivacyOff();
        LastCaptureBridgeSummary = _captureSession?.Copies.Summarize();
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Interlocked.Increment(ref _generation);

            // Privacy flush before tearing down pipes/process so no stale frames escape.
            _captureSession?.PrivacyOff();
            LastCaptureBridgeSummary = _captureSession?.Copies.Summarize();
            await CleanupCaptureAsync().ConfigureAwait(false);

            var process = _process;
            _process = null;
            var secret = _sessionStreamKey;
            await CleanupProcessAsync(process, secret).ConfigureAwait(false);
            ClearSessionLaunchState();

            // Cancel after cleanup so drains can still read graceful-quit output to EOF.
            try { _sessionCts?.Cancel(); } catch { /* ignore */ }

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
        _captureSession = captureSession;
        _ownsCaptureSession = ownsCaptureSession;

        var width = BgraScaler.EvenFloor(
            config.CaptureWidth > 0 ? config.CaptureWidth : Math.Max(2, captureSession.Video?.Width ?? 1280));
        var height = BgraScaler.EvenFloor(
            config.CaptureHeight > 0 ? config.CaptureHeight : Math.Max(2, captureSession.Video?.Height ?? 720));
        config.CaptureWidth = width;
        config.CaptureHeight = height;

        var frameRate = config.CaptureFrameRate > 0 ? config.CaptureFrameRate : 30;
        var bridge = new CapturePipeBridge(captureSession, width, height, frameRate);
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
        LastCaptureBridgeSummary = _captureSession?.Copies.Summarize();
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
        if (bridge is not null)
        {
            try { await bridge.DisposeAsync().ConfigureAwait(false); } catch { /* ignore */ }
        }

        var session = _captureSession;
        var owns = _ownsCaptureSession;
        _captureSession = null;
        _ownsCaptureSession = false;
        if (session is not null)
        {
            session.CaptureFaulted -= OnCaptureFaulted;
            LastCaptureBridgeSummary = session.Copies.Summarize();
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

                if (code == 0)
                {
                    await CleanupCaptureAsync().ConfigureAwait(false);
                    ClearSessionLaunchState();
                    SetStatus(StreamStatus.Stopped);
                    return;
                }

                if (ShouldAttemptRtmpRepublish(code))
                {
                    // Mark retry + reconnecting under the gate, then release so Stop can cancel
                    // while pipes/process relaunch (must not hold _gate across connect wait).
                    _rtmpRetryCount++;
                    LastFailure = null;
                    republishConfig = _activeConfig;
                    republishFfmpeg = _resolvedFfmpegPath;
                    attemptRepublish = republishConfig is not null && republishFfmpeg is not null;
                    if (attemptRepublish)
                    {
                        SetStatus(StreamStatus.Reconnecting);
                    }
                }

                if (!attemptRepublish)
                {
                    await CleanupCaptureAsync().ConfigureAwait(false);
                    ClearSessionLaunchState();
                    LastFailure = DiagnosticRedactor.Redact(FfmpegExitMessage.Describe(code), streamKey);
                    SetStatus(StreamStatus.Failed);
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
            SetStatus(StreamStatus.Failed);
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

            if (RepublishBackoff > TimeSpan.Zero)
            {
                await Task.Delay(RepublishBackoff, sessionToken).ConfigureAwait(false);
            }

            if (config.InputKind == CaptureInputKind.WindowsCapture)
            {
                await RecreateCaptureBridgeAsync(config, generation).ConfigureAwait(false);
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
                SetStatus(StreamStatus.Running);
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

                await CleanupCaptureAsync().ConfigureAwait(false);
                ClearSessionLaunchState();
                LastFailure = DiagnosticRedactor.Redact(
                    FfmpegExitMessage.Describe(disconnectCode) + " Republish failed: " + republishEx.Message,
                    streamKey);
                SetStatus(StreamStatus.Failed);
            }
            finally
            {
                try { _gate.Release(); } catch (ObjectDisposedException) { /* ignore */ }
            }
        }
    }

    private bool ShouldAttemptRtmpRepublish(int exitCode)
        => AutoRepublishOnRtmpDisconnect
           && _rtmpRetryCount < Math.Max(0, MaxRtmpRepublishAttempts)
           && FfmpegExitMessage.IsTransientRtmpDisconnect(exitCode)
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
                LastEncoderSelectionExplanation =
                    $"Using pre-resolved FFmpeg encoder id '{config.ResolvedFfmpegEncoder}'.";
                return true;
            }

            config.Encoder = EncoderLabels.NormalizeSaved(config.Encoder);
            // -encoders alone is not enough: runtime-verify HW before marking Available.
            var probe = await new FfmpegProbe()
                .ProbeAsync(resolvedFfmpeg, cancellationToken, verifyHardwareRuntime: true)
                .ConfigureAwait(false);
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
        catch (Exception ex)
        {
            LastFailure = "Encoder selection failed: " + ex.Message;
            return false;
        }
    }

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
                ?? true;

            if (!softOk)
            {
                throw;
            }

            var prior = config.ResolvedFfmpegEncoder ?? config.Encoder;
            config.ResolvedFfmpegEncoder = "libx264";
            config.Encoder = EncoderLabels.X264;
            if (_activeConfig is not null)
            {
                _activeConfig.ResolvedFfmpegEncoder = "libx264";
                _activeConfig.Encoder = EncoderLabels.X264;
            }

            LastEncoderSelectionExplanation =
                $"Hardware encode failed at launch ({prior}): {ex.Message}. Falling back to x264 (libx264).";
            LastEncoderSelection = new EncoderSelectionResult(
                prior,
                EncoderLabels.X264,
                "libx264",
                FellBack: true,
                Explanation: LastEncoderSelectionExplanation,
                LastEncoderSelection?.Capabilities ?? Array.Empty<EncoderCapability>());

            if (config.InputKind == CaptureInputKind.WindowsCapture && _captureSession is not null)
            {
                await RecreateCaptureBridgeAsync(config, generation).ConfigureAwait(false);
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
            var argumentList = FfmpegCommandBuilder.BuildArgumentList(config);
            LaunchArgumentsRedacted = FfmpegCommandBuilder.BuildDiagnosticSummary(config);
            if (_captureSession is not null)
            {
                LaunchArgumentsRedacted += " | " + _captureSession.Copies.Summarize();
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

    private async Task RecreateCaptureBridgeAsync(StreamConfig config, int generation)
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
        var bridge = new CapturePipeBridge(session, width, height, frameRate);
        try
        {
            bridge.BeginAccept();
        }
        catch
        {
            try { await bridge.DisposeAsync().ConfigureAwait(false); } catch { /* ignore */ }
            throw;
        }

        // Stop can run CleanupCapture while BeginAccept is in flight. Only publish the new
        // bridge if this republish generation is still current.
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (Volatile.Read(ref _generation) != generation || _captureSession is null)
            {
                try { await bridge.DisposeAsync().ConfigureAwait(false); } catch { /* ignore */ }
                throw new OperationCanceledException("Republish canceled during capture bridge recreate.");
            }

            config.CaptureWidth = width;
            config.CaptureHeight = height;
            config.CaptureVideoPipePath = bridge.VideoPipePath;
            config.CaptureAudioPipePath = bridge.AudioPipePath;
            _captureBridge = bridge;

            if (_activeConfig is not null)
            {
                _activeConfig.CaptureVideoPipePath = config.CaptureVideoPipePath;
                _activeConfig.CaptureAudioPipePath = config.CaptureAudioPipePath;
                _activeConfig.CaptureWidth = width;
                _activeConfig.CaptureHeight = height;
            }
        }
        finally
        {
            try { _gate.Release(); } catch (ObjectDisposedException) { /* ignore */ }
        }
    }

    private void ClearSessionLaunchState()
    {
        LastPostStreamSummary = _healthMonitor.BuildPostStreamSummary();
        _sessionStreamKey = null;
        _activeConfig = null;
        _resolvedFfmpegPath = null;
        _rtmpRetryCount = 0;
    }

    private static StreamConfig CloneConfig(StreamConfig config) => new()
    {
        ServerUrl = config.ServerUrl,
        StreamKey = config.StreamKey,
        Encoder = config.Encoder,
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
        TlsVerify = config.TlsVerify,
        TlsCaFilePath = config.TlsCaFilePath,
        RecordLocally = config.RecordLocally,
        LocalRecordingPath = config.LocalRecordingPath,
        Platform = config.Platform,
        ResolvedFfmpegEncoder = config.ResolvedFfmpegEncoder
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
