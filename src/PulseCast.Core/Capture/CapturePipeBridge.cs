using System.Diagnostics;
using System.IO.Pipes;

namespace PulseCast.App.Capture;

/// <summary>
/// Pumps queued CPU frames/samples into Windows named pipes for FFmpeg rawvideo/s16le inputs.
/// Bridge is explicitly CPU-copy based; see <see cref="CopyAccounting"/>.
/// </summary>
public sealed class CapturePipeBridge : IAsyncDisposable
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
    private readonly string? _pipeLeafVerticalVideo;
    private readonly string? _pipeLeafVerticalAudio;
    private CancellationTokenSource? _cts;
    private Task? _videoTask;
    private Task? _audioTask;
    private volatile NamedPipeServerStream? _videoPipe;
    private volatile NamedPipeServerStream? _audioPipe;
    private NamedPipeServerStream? _verticalVideoPipe;
    private NamedPipeServerStream? _verticalAudioPipe;
    private byte[]? _latestPortrait;
    private long _portraitEpoch;
    private volatile VerticalWriteWatchdog? _verticalWatchdog;

    /// <summary>Calls <paramref name="onStall"/> once if a vertical write stays blocked past the limit.</summary>
    internal void WatchVerticalWrites(TimeSpan limit, Action onStall) =>
        _verticalWatchdog = new VerticalWriteWatchdog(limit, onStall);
    private readonly CaptureFramePacer _pacer;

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

            await PumpVideoAsync(token).ConfigureAwait(false);
        }, CancellationToken.None);
        _session.AudioPipeline.HoldOutput(this);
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
        Stream pipe = _videoPipe ?? throw new InvalidOperationException("Video pipe missing.");
        if (_publishVertical) pipe = new ReplaceableLandscapePipe(() => _videoPipe);
        var clock = Stopwatch.StartNew();
        byte[]? latest = null;
        while (!token.IsCancellationRequested)
        {
            if (!_session.Privacy.TryAdmit())
            {
                _session.VideoQueue.Flush();
                latest = null;
                CoverPreview();
                _pacer.Reset();
                await Task.Delay(10, token).ConfigureAwait(false);
                continue;
            }

            // Claim the output slot first, so processing time counts toward its period,
            // then read back and compose only the newest frame.
            // Frames that arrive while waiting stay held for that slot.
            var wait = _pacer.DelayUntilEmit(clock.Elapsed);
            if (wait > TimeSpan.Zero)
            {
                var slice = wait > TimeSpan.FromMilliseconds(15) ? TimeSpan.FromMilliseconds(15) : wait;
                await Task.Delay(slice, token).ConfigureAwait(false);
                continue;
            }

            var epoch = _session.Privacy.Epoch;
            _session.VideoQueue.PullDeferred();
            if (_session.VideoQueue.TryDequeueNewest(out var frame) && frame is not null)
            {
                try
                {
                    latest = _compositor.Compose(
                        frame.Bgra,
                        frame.Width,
                        frame.Height,
                        _session.Copies);

                    // Milestone 2.3: portrait canvas from the same base before overlays mutate it.
                    PublishVerticalIfEnabled(latest);

                    // Milestone 2.2: overlays (stub camera / image / text) on the same
                    // canvas the pipe and preview publish — receiver matches preview.
                    if (_layers is not null)
                    {
                        LayerOverlayCompositor.Apply(latest, VideoWidth, VideoHeight, _layers);
                    }

                    // Copy into the preview slot before the next Compose reuses this canvas.
                    // Preview faults are isolated so they cannot kill the encode pipe.
                    PublishPreview(latest);
                }
                finally
                {
                    frame.Dispose();
                }
            }

            if (latest is null)
            {
                // Nothing to send yet; give the slot back so the first frame is not delayed.
                _pacer.Reset();
                await Task.Delay(2, token).ConfigureAwait(false);
                continue;
            }

            if (!_session.Privacy.TryAdmit() || _session.Privacy.Epoch != epoch)
            {
                // Privacy off arrived while this frame was being composed.
                latest = null;
                _pacer.Reset();
                continue;
            }

            try
            {
                await pipe.WriteAsync(latest, token).ConfigureAwait(false);
                _session.Copies.AddPipeWrite(latest.Length);
                _session.Copies.AddPublishedVideo();
                // Publish clock (monotonic), not capture timestamp — static/sparse sources
                // still advance the FPS window. Pipeline latency is once per compose.
                var publish100Ns = (long)(Stopwatch.GetTimestamp() * (10_000_000.0 / Stopwatch.Frequency));
                _compositor.Telemetry.RecordPublishedVideo(publish100Ns);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (IOException)
            {
                // Landscape FFmpeg disconnected — keep pumping vertical if dual-publish is on.
                if (!_publishVertical)
                {
                    break;
                }
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (InvalidOperationException)
            {
                break;
            }

            await TryWriteVerticalVideoAsync(token).ConfigureAwait(false);
        }
    }

    private async Task PumpAudioAsync(CancellationToken token)
    {
        Stream pipe = _audioPipe ?? throw new InvalidOperationException("Audio pipe missing.");
        if (_publishVertical) pipe = new ReplaceableLandscapePipe(() => _audioPipe);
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

            if (!_session.MixedAudioQueue.TryDequeue(out var chunk) || chunk is null)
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

                var verticalAudio = _verticalAudioPipe;
                if (verticalAudio is { IsConnected: true })
                {
                    try
                    {
                        _verticalWatchdog?.Begin(VerticalWriteWatchdog.Audio);
                        await verticalAudio.WriteAsync(pcm, token).ConfigureAwait(false);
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

    private async Task TryWriteVerticalVideoAsync(CancellationToken token)
    {
        var verticalPipe = _verticalVideoPipe;
        var portrait = _latestPortrait;
        if (!_publishVertical || verticalPipe is not { IsConnected: true } || portrait is null)
        {
            return;
        }

        // Privacy off may have arrived during the landscape write.
        if (!_session.Privacy.TryAdmit() || _session.Privacy.Epoch != _portraitEpoch)
        {
            _latestPortrait = null;
            return;
        }

        try
        {
            _verticalWatchdog?.Begin(VerticalWriteWatchdog.Video);
            await verticalPipe.WriteAsync(portrait, token).ConfigureAwait(false);
            _session.Copies.AddPipeWrite(portrait.Length);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (IOException)
        {
            // Vertical FFmpeg disconnected — landscape may still be publishing.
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

    private void PublishVerticalIfEnabled(byte[] landscapeBase)
    {
        var vertical = _verticalCanvas;
        var layers = _layers;
        // A published vertical lane keeps composing even if the preview toggle is off.
        if (vertical is null || layers is null || (!vertical.Enabled && !_publishVertical))
        {
            return;
        }

        var epoch = _session.Privacy.Epoch;
        try
        {
            // Copy base before landscape overlays mutate the shared compose buffer.
            var baseCopy = (byte[])landscapeBase.Clone();
            var portrait = VerticalCanvasCompositor.Compose(
                baseCopy,
                VideoWidth,
                VideoHeight,
                layers,
                vertical,
                _compositor.Telemetry,
                force: _publishVertical);
            if (portrait.Length == 0)
            {
                return;
            }

            _latestPortrait = portrait;
            _portraitEpoch = epoch;
            _verticalPreview?.Publish(portrait, vertical.Width, vertical.Height);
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
