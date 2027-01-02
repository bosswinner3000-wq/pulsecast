using System.Diagnostics;
using System.IO.Pipes;

namespace PulseCast.App.Capture;

/// <summary>An original screen frame carried from the preview into the live pump.</summary>
internal sealed record HeldScreenFrame(byte[] Bgra, int Width, int Height, long Epoch);

/// <summary>
/// Pumps queued CPU frames/samples into Windows named pipes for FFmpeg rawvideo/s16le inputs.
/// Bridge is explicitly CPU-copy based; see <see cref="CopyAccounting"/>.
/// </summary>
public sealed partial class CapturePipeBridge : IAsyncDisposable
{
    private readonly CaptureSession _session;
    private readonly D3D11FrameCompositor _compositor;
    private readonly PreviewFrameSlot? _preview;
    private readonly PreviewFrameSlot? _verticalPreview;
    private readonly PreviewLayerGraph? _layers;
    private readonly VerticalCanvas? _verticalCanvas;
    private readonly bool _publishVertical;
    private string _pipeLeafVideo;
    private string _pipeLeafAudio;
    private string? _pipeLeafVerticalVideo;
    private string? _pipeLeafVerticalAudio;
    private CancellationTokenSource? _cts;
    private Task? _videoTask;
    private Task? _audioTask;
    private volatile NamedPipeServerStream? _videoPipe;
    private volatile NamedPipeServerStream? _audioPipe;
    private volatile NamedPipeServerStream? _verticalVideoPipe;
    private volatile NamedPipeServerStream? _verticalAudioPipe;
    private byte[]? _latestPortrait;
    private byte[]? _portraitCanvas;
    private CaptureFramePacer _pacer;
    private byte[]? _overlayCanvas;
    private readonly FrameCrossfade _fade = new();
    private readonly FrameCrossfade _verticalFade = new();
    private TimedFade.Request? _fadeRequest;
    private long _fadeSeen;
    private readonly object _noFadeGate = new();
    private long _videoWritesStarted;
    private bool _previewOnly;
    private bool _carriedPending;
    private VideoFrameSample? _previewHeld;
    private long _previewHeldEpoch;
    private Task? _previewStop;
    private Task? _previewTask;
    private readonly object _previewStopGate = new();
    private volatile VerticalWriteWatchdog? _verticalWatchdog;

    /// <summary>Calls <paramref name="onStall"/> once if a vertical write stays blocked past the limit.</summary>
    internal void WatchVerticalWrites(TimeSpan limit, Action onStall)
    {
        _verticalWatchdog?.Dispose();
        _verticalWatchdog = new VerticalWriteWatchdog(limit, onStall);
    }

    public CapturePipeBridge(
        CaptureSession session,
        int videoWidth,
        int videoHeight,
        double frameRate = 30,
        CompositionMode compositionMode = CompositionMode.Letterbox,
        PreviewFrameSlot? preview = null,
        PreviewLayerGraph? layers = null,
        VerticalCanvas? verticalCanvas = null,
        PreviewFrameSlot? verticalPreview = null,
        bool publishVertical = false)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        if (videoWidth <= 0 || videoHeight <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(videoWidth));
        }

        _compositor = new D3D11FrameCompositor(videoWidth, videoHeight, compositionMode);
        VideoWidth = _compositor.OutputWidth;
        VideoHeight = _compositor.OutputHeight;
        _preview = preview;
        _layers = layers;
        _verticalCanvas = verticalCanvas;
        _verticalPreview = verticalPreview;
        _publishVertical = publishVertical && verticalCanvas is not null;
        _pacer = new CaptureFramePacer(frameRate);
        var suffix = Guid.NewGuid().ToString("N");
        _pipeLeafVideo = "pulsecast-v-" + suffix;
        _pipeLeafAudio = "pulsecast-a-" + suffix;
        if (_publishVertical)
        {
            _pipeLeafVerticalVideo = "pulsecast-vv-" + suffix;
            _pipeLeafVerticalAudio = "pulsecast-va-" + suffix;
        }
    }

    public string VideoPipePath => @"\\.\pipe\" + _pipeLeafVideo;
    public string AudioPipePath => @"\\.\pipe\" + _pipeLeafAudio;
    public string? VerticalVideoPipePath =>
        _pipeLeafVerticalVideo is null ? null : @"\\.\pipe\" + _pipeLeafVerticalVideo;
    public string? VerticalAudioPipePath =>
        _pipeLeafVerticalAudio is null ? null : @"\\.\pipe\" + _pipeLeafVerticalAudio;
    public bool PublishesVertical => _publishVertical;
    public int VideoWidth { get; }
    public int VideoHeight { get; }
    public D3D11FrameCompositor Compositor => _compositor;

    /// <summary>Landscape writes begun. Read under the privacy transition lock for an exact cut.</summary>
    internal long VideoWritesStarted => Interlocked.Read(ref _videoWritesStarted);

    /// <summary>For the unpaced performance harness. Call before <see cref="BeginAccept"/>.</summary>
    internal void DisableCatchUp(double frameRate) => _pacer = new CaptureFramePacer(frameRate, TimeSpan.Zero);

    /// <summary>Test seam: a slow test reader must not cut a catch-up short. Call before <see cref="BeginAccept"/>.</summary>
    internal void IgnoreSlowCatchUpWrites() => _pacer.IgnoreSlowWrites = true;

    private StartupTimeline? _startup;

    /// <summary>
    /// Keeps video and audio aligned across the wait while FFmpeg opens its output.
    /// Single output only. Call before <see cref="BeginAccept"/>.
    /// </summary>
    internal void AlignStartupTimelines()
    {
        if (!_publishVertical) _startup = new StartupTimeline();
    }

    private void EndStartupAlignment()
    {
        if (_startup is null) return;
        _startup.End();
        _startup = null;
        _session.AudioPipeline.SetSettling(this, false);
    }

    /// <summary>Moves both timelines past a startup stall. False leaves ordinary catch-up in charge.</summary>
    private bool RealignAfterStartupStall(TimeSpan now)
    {
        var telemetry = _compositor.Telemetry;
        var media = (telemetry.FreshFrames + telemetry.RepeatedFrames) * _pacer.Period.Ticks;
        var ahead = _session.AudioPipeline.Align(this, _session.Clock.Timestamp100Ns(), media);
        if (ahead < 0)
        {
            EndStartupAlignment();
            return false;
        }

        // Audio already sent cannot be taken back, so video catches up to it instead.
        _pacer.Reanchor(now, TimeSpan.FromTicks(ahead));
        telemetry.RecordStartupRealignment();
        return true;
    }

    /// <summary>Composes into the preview slots only. No pipes are opened and nothing is sent anywhere.</summary>
    internal void BeginPreview(double frameRate)
    {
        _previewOnly = true;
        DisableCatchUp(frameRate);
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        _session.VideoQueue.SetDeferredConsumer(true);
        _videoTask = _previewTask = Task.Run(() => PumpVideoAsync(token), CancellationToken.None);
    }

    /// <summary>Stops a preview pump once and returns the screen frame it held, if still allowed.</summary>
    internal async Task<HeldScreenFrame?> EndPreviewAsync()
    {
        Task stop;
        lock (_previewStopGate)
        {
            stop = _previewStop ??= StopAsync();
        }

        await stop.ConfigureAwait(false);
        lock (_previewStopGate)
        {
            if (_previewTask is not { IsCompleted: true } || _previewHeld is not { } held) return null;
            _previewHeld = null;
            using (held)
            {
                return IsCurrent(_previewHeldEpoch)
                    ? new HeldScreenFrame(held.Bgra.ToArray(), held.Width, held.Height, _previewHeldEpoch)
                    : null;
            }
        }
    }

    /// <summary>Stops a preview pump and drops the frame it held.</summary>
    internal async Task DiscardPreviewAsync()
    {
        Task stop;
        lock (_previewStopGate)
        {
            stop = _previewStop ??= StopAsync();
        }

        await stop.ConfigureAwait(false);
        lock (_previewStopGate)
        {
            if (_previewTask is { IsCompleted: true })
            {
                _previewHeld?.Dispose();
                _previewHeld = null;
            }
        }
    }

    /// <summary>Creates pipe servers and begins waiting for FFmpeg clients (non-blocking).</summary>
    public void BeginAccept()
    {
        _cts = new CancellationTokenSource();
        _videoPipe = new NamedPipeServerStream(
            _pipeLeafVideo,
            PipeDirection.Out,
            1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous);
        _audioPipe = new NamedPipeServerStream(
            _pipeLeafAudio,
            PipeDirection.Out,
            1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous);

        if (_publishVertical && _pipeLeafVerticalVideo is not null && _pipeLeafVerticalAudio is not null)
        {
            _verticalVideoPipe = new NamedPipeServerStream(
                _pipeLeafVerticalVideo,
                PipeDirection.Out,
                1,
                PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous);
            _verticalAudioPipe = new NamedPipeServerStream(
                _pipeLeafVerticalAudio,
                PipeDirection.Out,
                1,
                PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous);
        }

        var token = _cts.Token;
        _session.VideoQueue.SetDeferredConsumer(true);
        // Start each pump as soon as its own pipe connects so FFmpeg can probe video
        // without waiting for the audio pipe handshake.
        _videoTask = Task.Run(async () =>
        {
            var landscapeConnect = _videoPipe.WaitForConnectionAsync(token);
            // FFmpeg opens audio only after reading video, and the vertical encoder starts
            // after the landscape one is connected. Waiting for it here would deadlock.
            AcceptInBackground(_verticalVideoPipe, token);
            await landscapeConnect.ConfigureAwait(false);

            if (_session.PreviewPump is { } previewPump && !token.IsCancellationRequested)
            {
                _session.HeldScreen = await previewPump.EndPreviewAsync().ConfigureAwait(false);
                _session.PreviewPump = null;
                _session.VideoQueue.SetDeferredConsumer(true);
            }

            await PumpVideoAsync(token).ConfigureAwait(false);
        }, CancellationToken.None);
        _session.AudioPipeline.HoldOutput(this);
        if (_startup is not null) _session.AudioPipeline.SetSettling(this, true);
        _audioTask = Task.Run(async () =>
        {
            var landscapeConnect = _audioPipe.WaitForConnectionAsync(token);
            // FFmpeg opens audio only after reading video, and the vertical encoder starts
            // after the landscape one is connected. Waiting for it here would deadlock.
            AcceptInBackground(_verticalAudioPipe, token);
            await landscapeConnect.ConfigureAwait(false);

            await PumpAudioAsync(token).ConfigureAwait(false);
        }, CancellationToken.None);
    }

    private static void AcceptInBackground(NamedPipeServerStream? pipe, CancellationToken token)
    {
        // The pumps check IsConnected, so a late vertical client joins on the next slot.
        _ = pipe?.WaitForConnectionAsync(token).ContinueWith(
            t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
    }

    /// <summary>
    /// Waits until both pumps have either connected or failed, racing an optional early-exit signal.
    /// </summary>
    public async Task CompleteConnectAndPumpAsync(
        TimeSpan timeout,
        CancellationToken cancellationToken = default,
        Task? failFast = null)
    {
        if (_videoTask is null || _audioTask is null)
        {
            throw new InvalidOperationException("BeginAccept must be called first.");
        }

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _cts?.Token ?? CancellationToken.None);
        linked.CancelAfter(timeout);

        var connectGate = Task.WhenAll(
            WaitUntilConnectedAsync(_videoPipe, linked.Token),
            WaitUntilConnectedAsync(_audioPipe, linked.Token));

        if (failFast is null)
        {
            await connectGate.ConfigureAwait(false);
            return;
        }

        var winner = await Task.WhenAny(connectGate, failFast).ConfigureAwait(false);
        if (winner == failFast)
        {
            var code = failFast.IsCompletedSuccessfully && failFast is Task<int> ti ? ti.Result : -1;
            throw new InvalidOperationException($"FFmpeg exited during capture pipe connect (code {code}).");
        }

        await connectGate.ConfigureAwait(false);
    }

    private static async Task WaitUntilConnectedAsync(NamedPipeServerStream? pipe, CancellationToken token)
    {
        if (pipe is null)
        {
            throw new InvalidOperationException("Pipe missing.");
        }

        while (!pipe.IsConnected)
        {
            token.ThrowIfCancellationRequested();
            await Task.Delay(20, token).ConfigureAwait(false);
        }
    }

    private readonly object _landscapeGate = new();
    private bool _stopping;

    /// <summary>
    /// Dual output only: swaps in fresh landscape pipes for a reconnecting primary
    /// publisher. The pumps and the vertical pipes keep running.
    /// </summary>
    internal void ReopenLandscapePipes()
    {
        NamedPipeServerStream? oldVideo, oldAudio;
        string oldVideoLeaf, oldAudioLeaf;
        lock (_landscapeGate)
        {
            if (!_publishVertical || _stopping || _cts is null)
            {
                throw new OperationCanceledException("Capture bridge is stopping.");
            }

            var token = _cts.Token;
            var suffix = Guid.NewGuid().ToString("N");
            var videoLeaf = "pulsecast-v-" + suffix;
            var audioLeaf = "pulsecast-a-" + suffix;
            var video = new NamedPipeServerStream(
                videoLeaf, PipeDirection.Out, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
            var audio = new NamedPipeServerStream(
                audioLeaf, PipeDirection.Out, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
            AcceptInBackground(video, token);
            AcceptInBackground(audio, token);

            (oldVideo, oldAudio, oldVideoLeaf, oldAudioLeaf) = (_videoPipe, _audioPipe, _pipeLeafVideo, _pipeLeafAudio);
            _pipeLeafVideo = videoLeaf;
            _pipeLeafAudio = audioLeaf;
            _videoPipe = video;
            _audioPipe = audio;
        }

        UnblockAccept(oldVideo, oldVideoLeaf);
        UnblockAccept(oldAudio, oldAudioLeaf);
        DisposePipe(oldVideo);
        DisposePipe(oldAudio);
    }

    public async Task StopAsync()
    {
        lock (_landscapeGate)
        {
            _stopping = true;
        }

        _verticalWatchdog?.Dispose();
        _landscapeWatchdog?.Dispose();
        try { _cts?.Cancel(); } catch { /* ignore */ }
        // Leave any held frame for a replacement bridge. Reading it here would let a
        // stalled GPU readback block this bounded teardown.
        _session.VideoQueue.SetDeferredConsumer(false);

        // WaitForConnectionAsync is not reliably cancelled on Windows, and disposing
        // the server while that wait is pending can deadlock. Connect a short-lived
        // client so the accept completes, then bound the pump wait and the dispose.
        var videoPipe = _videoPipe;
        var audioPipe = _audioPipe;
        var verticalVideoPipe = _verticalVideoPipe;
        var verticalAudioPipe = _verticalAudioPipe;
        UnblockAccept(videoPipe, _pipeLeafVideo);
        UnblockAccept(audioPipe, _pipeLeafAudio);
        if (_pipeLeafVerticalVideo is not null)
        {
            UnblockAccept(verticalVideoPipe, _pipeLeafVerticalVideo);
        }

        if (_pipeLeafVerticalAudio is not null)
        {
            UnblockAccept(verticalAudioPipe, _pipeLeafVerticalAudio);
        }

        await AwaitPumpsAsync(_videoTask, _audioTask).ConfigureAwait(false);
        if (!_previewOnly && _videoTask is { IsCompleted: true }) HandOverLiveFrame();
        _session.AudioPipeline.ReleaseHold(this);

        DisposePipe(videoPipe);
        DisposePipe(audioPipe);
        DisposePipe(verticalVideoPipe);
        DisposePipe(verticalAudioPipe);

        _videoPipe = null;
        _audioPipe = null;
        _verticalVideoPipe = null;
        _verticalAudioPipe = null;
        try { _cts?.Dispose(); } catch { /* ignore */ }
        _cts = null;
        _videoTask = null;
        _audioTask = null;
    }

    private static void UnblockAccept(NamedPipeServerStream? pipe, string leaf)
    {
        if (pipe is null)
        {
            return;
        }

        try
        {
            if (pipe.IsConnected)
            {
                return;
            }
        }
        catch (Exception)
        {
            return;
        }

        try
        {
            using var client = new NamedPipeClientStream(".", leaf, PipeDirection.In);
            var connect = client.ConnectAsync();
            if (!connect.Wait(TimeSpan.FromMilliseconds(250)))
            {
                return;
            }
        }
        catch (Exception)
        {
            // The server may already be connected, cancelled, or gone.
        }
    }

    private static async Task AwaitPumpsAsync(Task? videoTask, Task? audioTask)
    {
        var pending = new List<Task>(2);
        if (videoTask is not null) pending.Add(videoTask);
        if (audioTask is not null) pending.Add(audioTask);
        if (pending.Count == 0)
        {
            return;
        }

        try
        {
            var all = Task.WhenAll(pending);
            var finished = await Task.WhenAny(all, Task.Delay(TimeSpan.FromSeconds(3))).ConfigureAwait(false);
            if (finished == all)
            {
                await all.ConfigureAwait(false);
            }
        }
        catch
        {
            // Pump faults must not block teardown.
        }
    }

    private static void DisposePipe(NamedPipeServerStream? pipe)
    {
        if (pipe is null)
        {
            return;
        }

        var dispose = Task.Run(() =>
        {
            try { pipe.Dispose(); } catch { /* ignore */ }
        });
        dispose.Wait(TimeSpan.FromSeconds(2));
    }

    public async ValueTask DisposeAsync() => await StopAsync().ConfigureAwait(false);

    private async Task PumpVideoAsync(CancellationToken token)
    {
        Stream? pipe = _previewOnly ? null : _videoPipe ?? throw new InvalidOperationException("Video pipe missing.");
        if (_publishVertical) pipe = WatchedLandscapePipe(() => _videoPipe, VerticalWriteWatchdog.Video);
        var clock = Stopwatch.StartNew();
        var telemetry = _compositor.Telemetry;
        byte[]? baseFrame = null; // Composed screen without overlays.
        byte[]? latest = null;
        var heldEpoch = _session.Privacy.Epoch;
        DropFade(); // Requests from before this pump are stale.

        void DropHeldFrames()
        {
            DropFade();
            baseFrame = null;
            latest = null;
            _latestPortrait = null;
            _portraitCanvas = null;
            _previewHeld?.Dispose();
            _previewHeld = null;
            _session.HeldScreen = null;
            _pacer.Reset();
            EndStartupAlignment();
        }

        var carried = _previewOnly ? null : _session.HeldScreen;
        if (carried is not null && IsCurrent(carried.Epoch))
        {
            baseFrame = _compositor.Compose(carried.Bgra, carried.Width, carried.Height, _session.Copies);
            heldEpoch = carried.Epoch;
            _carriedPending = true;
        }

        while (!token.IsCancellationRequested)
        {
            if (!_session.Privacy.TryAdmit())
            {
                _session.VideoQueue.Flush();
                DropHeldFrames();
                CoverPreview();
                await Task.Delay(10, token).ConfigureAwait(false);
                continue;
            }

            var currentEpoch = _session.Privacy.Epoch;
            if (currentEpoch != heldEpoch)
            {
                // Privacy went off and back on between two checks.
                DropHeldFrames();
                heldEpoch = currentEpoch;
            }

            // Claim the output slot first, so processing time counts toward its period,
            // then read back and compose only the newest frame.
            // Frames that arrive while waiting stay held for that slot.
            var claimedAt = clock.Elapsed;
            var wait = _pacer.DelayUntilEmit(claimedAt);
            if (wait > TimeSpan.Zero)
            {
                var slice = wait > TimeSpan.FromMilliseconds(15) ? TimeSpan.FromMilliseconds(15) : wait;
                await Task.Delay(slice, token).ConfigureAwait(false);
                continue;
            }

            var late = _pacer.Lateness(claimedAt);
            if (_startup is { } startup && latest is not null)
            {
                if (startup.TakeRealignment(_session.AudioPipeline.NeedsAlignment)) RealignAfterStartupStall(claimedAt);
                else if (!startup.Settling) EndStartupAlignment();
            }

            var epoch = heldEpoch;
            if (latest is null && !_carriedPending)
            {
                // Nothing is held, so a frame queued after a just-ended privacy off is valid.
                epoch = heldEpoch = _session.Privacy.Epoch;
            }

            if (pipe is not null && latest is not null && _pacer.CatchUpFrames > 0)
            {
                // Fill missed slots with what was on screen then, so the frame
                // composed below lands at its real time and stays in sync with audio.
                var burstStart = clock.Elapsed;
                for (var i = 0; IsCurrent(epoch); i++)
                {
                    var now = clock.Elapsed;
                    if (!_pacer.ContinueCatchUp(i, now - burstStart, now))
                    {
                        break;
                    }

                    if (!await WriteVideoAsync(pipe, latest, epoch, repeated: true, token).ConfigureAwait(false))
                    {
                        return;
                    }

                    if (_startup is { } starting)
                    {
                        var done = clock.Elapsed;
                        starting.RecordWrite(done - now, done, _session.AudioPipeline.NeedsAlignment);
                        if (!starting.TakeRealignment())
                        {
                            if (!starting.Settling) EndStartupAlignment();
                        }
                        else if (RealignAfterStartupStall(done))
                        {
                            // Start over with the catch-up the realignment asked for, if any.
                            burstStart = done;
                            i = -1;
                        }
                    }
                }

                if (!IsCurrent(epoch))
                {
                    DropHeldFrames();
                    continue;
                }
            }

            telemetry.RecordSkippedFrames(_pacer.SkippedFrames);
            BeginFadeIfRequested(latest); // Before a new screen frame reuses this buffer.
            var readStart = clock.Elapsed;
            var fresh = _carriedPending;
            _carriedPending = false;
            _session.VideoQueue.PullDeferred();
            if (_session.VideoQueue.TryDequeueNewest(out var frame) && frame is not null)
            {
                var keep = false;
                try
                {
                    baseFrame = _compositor.Compose(
                        frame.Bgra,
                        frame.Width,
                        frame.Height,
                        _session.Copies);
                    fresh = true;
                    if (_previewOnly)
                    {
                        _previewHeld?.Dispose();
                        _previewHeld = frame;
                        _previewHeldEpoch = epoch;
                        keep = true;
                    }
                    else
                    {
                        _session.HeldScreen = null;
                        _liveHeld = new HeldScreenFrame(baseFrame, VideoWidth, VideoHeight, epoch);
                    }
                }
                finally
                {
                    if (!keep) frame.Dispose();
                }
            }

            var readDone = clock.Elapsed;
            if (baseFrame is null)
            {
                // Nothing to send yet; give the slot back so the first frame is not delayed.
                _pacer.Reset();
                await Task.Delay(2, token).ConfigureAwait(false);
                continue;
            }

            // Overlays such as the camera change even when the screen is static, so
            // repaint them on every slot. With nothing to repaint, the base is the output.
            bool repaint;
            byte[]? portrait = null;
            lock (_layers?.Fade.ComposeGate ?? _noFadeGate)
            {
                BeginFadeIfRequested(latest);
                var hasLayers = _layers is { HasVisibleLayers: true };
                var hasVertical = _layers is not null && (_publishVertical || _verticalCanvas is { Enabled: true });
                var hadLayers = latest is not null && !ReferenceEquals(latest, baseFrame);
                var cameraOnly = _layers is not null && _verticalCanvas is { IsCameraOnly: true };
                repaint = fresh || hasLayers || cameraOnly || hasVertical || hadLayers || _fade.IsActive;
                if (repaint)
                {
                    if (!IsCurrent(epoch))
                    {
                        DropHeldFrames();
                        continue;
                    }

                    // Milestone 2.3: portrait canvas from the same base, which stays free of overlays.
                    portrait = ComposeVerticalIfEnabled(baseFrame);

                    // Milestone 2.2: overlays (stub camera / image / text) on the same
                    // canvas the pipe and preview publish — receiver matches preview.
                    latest = baseFrame;
                    if (hasLayers || cameraOnly)
                    {
                        _overlayCanvas ??= new byte[baseFrame.Length];
                        if (cameraOnly) VerticalCanvas.FillBlack(_overlayCanvas);
                        else baseFrame.CopyTo(_overlayCanvas, 0);
                        LayerOverlayCompositor.Apply(_overlayCanvas, VideoWidth, VideoHeight, _layers!, cameraOnly ? _verticalCanvas!.StandIn() : null);
                        latest = _overlayCanvas;
                    }

                    latest = ApplyFade(latest);
                }
            }

            if (repaint)
            {
                if (portrait is not null && IsCurrent(epoch))
                {
                    PublishVerticalPreview(portrait);
                }

                // Copy into the preview slot before the next slot reuses this canvas.
                // Preview faults are isolated so they cannot kill the encode pipe.
                if (IsCurrent(epoch))
                {
                    PublishPreview(latest!);
                }
            }

            if (!IsCurrent(epoch))
            {
                // Privacy off arrived while this frame was being composed.
                DropHeldFrames();
                continue;
            }

            if (pipe is null)
            {
                continue;
            }

            var writeStart = clock.Elapsed;
            if (!await WriteVideoAsync(pipe, latest!, epoch, repeated: false, token).ConfigureAwait(false))
            {
                break;
            }

            var written = clock.Elapsed;
            _pacer.RecordFreshWrite(written - writeStart);
            telemetry.RecordStages(late, readDone - readStart, writeStart - readDone, written - writeStart);
            if (_startup is { } settling)
            {
                settling.RecordWrite(written - writeStart, written, _session.AudioPipeline.NeedsAlignment);
                if (!settling.Settling) EndStartupAlignment();
            }


        }
    }

    /// <summary>Snapshots what is on screen before this slot overwrites it.</summary>
    private void BeginFadeIfRequested(byte[]? shown)
    {
        var fade = _layers?.Fade;
        var request = fade?.Current;
        if (fade is null || request is null || request.Id == _fadeSeen)
        {
            return;
        }

        _fadeSeen = request.Id;
        if (shown is null || request.Progress(fade.Clock()) >= 1)
        {
            // Nothing shown yet, or nothing since privacy off, so switch at once.
            DropFade();
            return;
        }

        _fadeRequest = request;
        _fade.Start(shown);
        _verticalFade.Start(_latestPortrait);
    }

    /// <summary>1 when there is no fade or it was cancelled.</summary>
    private double FadeProgress()
    {
        var fade = _layers?.Fade;
        return fade is not null && _fadeRequest is { } request && fade.Current is not null
            ? request.Progress(fade.Clock())
            : 1;
    }

    private byte[] ApplyFade(byte[] composed)
    {
        if (!_fade.IsActive)
        {
            return composed;
        }

        var output = _fade.Apply(composed, FadeProgress());
        if (!_fade.IsActive)
        {
            // Leave _fadeSeen alone so a request that just arrived still runs.
            _verticalFade.Clear();
            _fadeRequest = null;
        }

        return output;
    }

    private void DropFade()
    {
        _fade.Clear();
        _verticalFade.Clear();
        _fadeRequest = null;
        _fadeSeen = _layers?.Fade.Current?.Id ?? _fadeSeen;
    }

    private bool IsCurrent(long epoch) => _session.Privacy.TryAdmit() && _session.Privacy.Epoch == epoch;

    /// <summary>Writes one output slot to each lane. False means the pump should stop.</summary>
    private async Task<bool> WriteVideoAsync(
        Stream pipe,
        byte[] frame,
        long epoch,
        bool repeated,
        CancellationToken token)
    {
        var delivered = false;
        try
        {
            ValueTask write;
            lock (_session.Privacy.TransitionLock)
            {
                if (!IsCurrent(epoch))
                {
                    return true;
                }

                write = pipe.WriteAsync(frame.AsMemory(), token);
                Interlocked.Increment(ref _videoWritesStarted);
            }

            await write.ConfigureAwait(false);
            delivered = true;
            _session.Copies.AddPipeWrite(frame.Length);
            _session.Copies.AddPublishedVideo();
            // Publish clock (monotonic), not capture timestamp — static/sparse sources
            // still advance the FPS window. Pipeline latency is once per compose.
            var publish100Ns = (long)(Stopwatch.GetTimestamp() * (10_000_000.0 / Stopwatch.Frequency));
            _compositor.Telemetry.RecordPublishedVideo(publish100Ns);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (IOException)
        {
            // Landscape FFmpeg disconnected — keep pumping vertical if dual-publish is on.
            if (!_publishVertical)
            {
                return false;
            }
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }

        delivered |= await TryWriteVerticalVideoAsync(epoch, token).ConfigureAwait(false);
        if (delivered && repeated)
        {
            _compositor.Telemetry.RecordRepeatedFrame();
        }
        else if (delivered)
        {
            _compositor.Telemetry.RecordFreshFrame();
        }

        return true;
    }

    private async Task PumpAudioAsync(CancellationToken token)
    {
        Stream pipe = _audioPipe ?? throw new InvalidOperationException("Audio pipe missing.");
        if (_publishVertical) pipe = WatchedLandscapePipe(() => _audioPipe, VerticalWriteWatchdog.Audio);
        if (!token.IsCancellationRequested)
        {
            _session.AudioPipeline.BeginOutput(this, _session.Clock.Timestamp100Ns());
        }

        while (!token.IsCancellationRequested)
        {
            if (!_session.Privacy.TryAdmit())
            {
                _session.MixedAudioQueue.Flush();
                await Task.Delay(10, token).ConfigureAwait(false);
                continue;
            }

            if (!_session.AudioPipeline.TryTake(this, out var chunk) || chunk is null)
            {
                await Task.Delay(2, token).ConfigureAwait(false);
                continue;
            }

            try
            {
                var pcm = chunk.Pcm.ToArray();
                try
                {
                    await pipe.WriteAsync(pcm, token).ConfigureAwait(false);
                    _session.Copies.AddPipeWrite(chunk.ByteLength);
                    _session.Copies.AddPublishedAudio();
                }
                catch (IOException) when (_publishVertical)
                {
                    // Landscape audio client gone; still feed vertical lane.
                }

                if (_verticalAudioPipe is { IsConnected: true })
                {
                    try
                    {
                        _verticalWatchdog?.Begin(VerticalWriteWatchdog.Audio);
                        await VerticalAudioOut.WriteAsync(pcm, token).ConfigureAwait(false);
                        _session.Copies.AddPipeWrite(chunk.ByteLength);
                    }
                    catch (IOException)
                    {
                        // Vertical audio client gone; landscape may still be alive.
                    }
                    finally
                    {
                        _verticalWatchdog?.End(VerticalWriteWatchdog.Audio);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (IOException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (InvalidOperationException)
            {
                break;
            }
            finally
            {
                chunk.Dispose();
            }
        }
    }

    private async Task<bool> TryWriteVerticalVideoAsync(long epoch, CancellationToken token)
    {
        var portrait = _latestPortrait;
        if (!_publishVertical || _verticalVideoPipe is not { IsConnected: true } || portrait is null)
        {
            return false;
        }

        try
        {
            _verticalWatchdog?.Begin(VerticalWriteWatchdog.Video);
            ValueTask write;
            lock (_session.Privacy.TransitionLock)
            {
                if (!IsCurrent(epoch))
                {
                    return false;
                }

                write = VerticalVideoOut.WriteAsync(portrait.AsMemory(), token);
            }

            await write.ConfigureAwait(false);
            _session.Copies.AddPipeWrite(portrait.Length);
            return true;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (IOException)
        {
            // Vertical FFmpeg disconnected — landscape may still be publishing.
            return false;
        }
        finally
        {
            _verticalWatchdog?.End(VerticalWriteWatchdog.Video);
        }
    }

    private void PublishPreview(byte[] bgra)
    {
        var preview = _preview;
        if (preview is null)
        {
            return;
        }

        try
        {
            preview.Publish(bgra, VideoWidth, VideoHeight);
        }
        catch (Exception)
        {
            // A BeginInvoke or preview-sink fault must not fault _videoTask.
        }
    }

    private byte[]? ComposeVerticalIfEnabled(byte[] landscapeBase)
    {
        var vertical = _verticalCanvas;
        var layers = _layers;
        // A published vertical lane keeps composing even if the preview toggle is off.
        if (vertical is null || layers is null || (!vertical.Enabled && !_publishVertical))
        {
            return null;
        }

        try
        {
            var portrait = VerticalCanvasCompositor.Compose(
                landscapeBase,
                VideoWidth,
                VideoHeight,
                layers,
                vertical,
                _compositor.Telemetry,
                force: _publishVertical,
                reuse: _portraitCanvas);
            if (portrait.Length == 0)
            {
                return null;
            }

            // The previous write has finished and a pending fade has copied it.
            _portraitCanvas = portrait;

            if (_verticalFade.IsActive)
            {
                portrait = _verticalFade.Apply(portrait, FadeProgress());
            }

            _latestPortrait = portrait;
            return portrait;
        }
        catch (Exception)
        {
            // Vertical preview/telemetry faults must not kill the encode pipe.
            // Never send a half-painted reused canvas.
            if (_portraitCanvas is not null && ReferenceEquals(_latestPortrait, _portraitCanvas))
            {
                _latestPortrait = null;
            }

            _portraitCanvas = null;
            return null;
        }
    }

    private void PublishVerticalPreview(byte[] portrait)
    {
        try
        {
            _verticalPreview?.Publish(portrait, _verticalCanvas!.Width, _verticalCanvas.Height);
        }
        catch (Exception)
        {
            // Vertical preview/telemetry faults must not kill the encode pipe.
        }
    }

    private void CoverPreview()
    {
        // A privacy-loop iteration can finish after capture has already resumed.
        // Do not re-cover a live preview in that window.
        if (!_session.Privacy.IsPrivacyOff)
        {
            return;
        }

        try
        {
            _verticalPreview?.ShowPrivacyCover();
        }
        catch (Exception)
        {
            // Ignore vertical cover faults.
        }

        var preview = _preview;
        if (preview is not null)
        {
            try
            {
                preview.ShowPrivacyCover();
            }
            catch (Exception)
            {
                // A BeginInvoke or preview-sink fault must not fault _videoTask.
            }
        }

        if (!_session.Privacy.IsPrivacyOff)
        {
            try { preview?.ClearPrivacyCover(); } catch { /* ignore */ }
            try { _verticalPreview?.ClearPrivacyCover(); } catch { /* ignore */ }
        }
    }
}
