using System.IO.Pipes;

namespace PulseCast.App.Capture;

public sealed partial class CapturePipeBridge
{
    // The composed screen without overlays. Only this pump's compositor writes to it.
    private HeldScreenFrame? _liveHeld;
    // Indexed by lane: 0 landscape, 1 vertical.
    private readonly VerticalWriteWatchdog?[] _laneWatchdogs = new VerticalWriteWatchdog?[2];
    private readonly (TimeSpan Limit, Action OnStall)?[] _laneWatches = new (TimeSpan, Action)?[2];
    private readonly WatchedPipe?[,] _watchedPipes = new WatchedPipe?[2, 2];

    /// <summary>
    /// Leaves the newest composed screen frame for a replacement bridge, so a reconnect on a
    /// static screen has something to send. Only called once the pump has finished.
    /// </summary>
    private void HandOverLiveFrame()
    {
        if (_liveHeld is not { } held) return;
        _liveHeld = null;
        // The epoch is checked here and again by the next bridge.
        if (!IsCurrent(held.Epoch)) return;
        var copy = held with { Bgra = held.Bgra.AsSpan(0, held.Width * held.Height * 4).ToArray() };
        lock (_session.Privacy.TransitionLock)
        {
            if (IsCurrent(copy.Epoch)) _session.HeldScreen = copy;
        }
    }

    /// <summary>Calls <paramref name="onStall"/> once if a write on that lane stays blocked past the limit.</summary>
    internal void WatchLaneWrites(bool vertical, TimeSpan limit, Action onStall)
    {
        lock (_landscapeGate)
        {
            if (!_stopping) ArmLane(vertical ? 1 : 0, limit, onStall);
        }
    }

    private void ArmLane(int lane, TimeSpan limit, Action onStall)
    {
        VerticalWriteWatchdog? watchdog = null;
        watchdog = new VerticalWriteWatchdog(limit, () => OnLaneStall(lane, watchdog!, limit, onStall));
        _laneWatchdogs[lane]?.Dispose();
        _laneWatchdogs[lane] = watchdog;
        _laneWatches[lane] = (limit, onStall);
        // A write blocked before the watch began counts too.
        for (var stream = 0; stream < 2; stream++) _watchedPipes[lane, stream]?.Adopt(watchdog);
    }

    /// <summary>
    /// When one encoder stops reading, the other is left waiting for its missing input.
    /// Only one lane is ended. The other gets a fresh limit.
    /// </summary>
    private void OnLaneStall(int lane, VerticalWriteWatchdog watchdog, TimeSpan limit, Action onStall)
    {
        lock (_landscapeGate)
        {
            if (_stopping || !ReferenceEquals(_laneWatchdogs[lane], watchdog)) return;
            if (_laneWatches[1 - lane] is not null && TryFindCrossedWrites(limit, out var videoLane))
            {
                _ = BlameAfterProbeAsync(videoLane, limit);
                return;
            }

            Blame(lane);
        }

        onStall();
    }

    // One lane holds up video and the other holds up audio. Either could be the cause.
    private bool TryFindCrossedWrites(TimeSpan limit, out int videoLane)
    {
        var now = System.Diagnostics.Stopwatch.GetTimestamp();
        var settled = (long)(limit.TotalSeconds / 4 * System.Diagnostics.Stopwatch.Frequency);
        bool Blocked(int lane, int stream) =>
            _watchedPipes[lane, stream] is { Since: not long.MaxValue } pipe && now - pipe.Since >= settled;

        for (videoLane = 0; videoLane < 2; videoLane++)
        {
            if (Blocked(videoLane, VerticalWriteWatchdog.Video) && Blocked(1 - videoLane, VerticalWriteWatchdog.Audio))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Which write began first does not show the cause, so this lets audio past the lane
    /// holding it up. If the other lane then takes video, it was only waiting for audio.
    /// </summary>
    private async Task BlameAfterProbeAsync(int videoLane, TimeSpan limit)
    {
        var audioLane = 1 - videoLane;
        var video = _watchedPipes[videoLane, VerticalWriteWatchdog.Video]!;
        var since = video.Since;
        var watches = new[] { _laneWatches[0]!.Value, _laneWatches[1]!.Value };
        var probes = new VerticalWriteWatchdog[2];
        for (var lane = 0; lane < 2; lane++)
        {
            _laneWatchdogs[lane]?.Dispose();
            _laneWatchdogs[lane] = probes[lane] = new VerticalWriteWatchdog(limit, () => { });
        }

        _watchedPipes[audioLane, VerticalWriteWatchdog.Audio]!.Bypass();
        var patience = TimeSpan.FromSeconds(Math.Min(3, limit.TotalSeconds / 2));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        bool ended = false, resumed = false;
        while (!ended && clock.Elapsed < patience)
        {
            await Task.Delay(20).ConfigureAwait(false);
            lock (_landscapeGate)
            {
                ended = video.Since != since;
                resumed = video.LastDelivered >= since; // A later write may have finished too.
            }
        }

        // A write that failed shows only that its encoder is gone, so nobody is blamed.
        int? blamed = resumed ? audioLane : ended ? null : videoLane;
        lock (_landscapeGate)
        {
            if (_stopping) return;
            // A lane that was replaced meanwhile is left alone.
            for (var lane = 0; lane < 2; lane++)
            {
                if (!ReferenceEquals(_laneWatchdogs[lane], probes[lane]))
                {
                    var kept = 1 - lane;
                    if (ReferenceEquals(_laneWatchdogs[kept], probes[kept])) ArmLane(kept, watches[kept].Limit, watches[kept].OnStall);
                    return;
                }
            }

            if (blamed is null)
            {
                for (var lane = 0; lane < 2; lane++) ArmLane(lane, watches[lane].Limit, watches[lane].OnStall);
                return;
            }

            Blame(blamed.Value);
        }

        try { watches[blamed.Value].OnStall(); } catch { /* The encoder may already be gone. */ }
    }

    private void Blame(int lane)
    {
        if (_laneWatches[1 - lane] is { } watch) ArmLane(1 - lane, watch.Limit, watch.OnStall);
        _laneWatches[lane] = null;
    }

    private void StopLaneWatchdogs()
    {
        lock (_landscapeGate)
        {
            foreach (var watchdog in _laneWatchdogs) watchdog?.Dispose();
        }
    }

    private Stream WatchedLandscapePipe(Func<NamedPipeServerStream?> current, int stream) => Watched(current, 0, stream);

    private Stream Watched(Func<NamedPipeServerStream?> current, int lane, int stream)
    {
        var pipe = new WatchedPipe(new ReplaceableLandscapePipe(current), this, lane, stream);
        lock (_landscapeGate) _watchedPipes[lane, stream] = pipe;
        return pipe;
    }

    private sealed class WatchedPipe(Stream inner, CapturePipeBridge owner, int lane, int stream) : Stream
    {
        private TaskCompletionSource? _bypass;
        private Task? _bypassed;

        public long Since { get; private set; } = long.MaxValue;

        /// <summary>When the newest write that succeeded began.</summary>
        public long LastDelivered { get; private set; }

        public void Adopt(VerticalWriteWatchdog watchdog)
        {
            if (Since != long.MaxValue) watchdog.Begin(stream);
        }

        /// <summary>Releases the pump. The write stays pending and later ones are skipped until it ends.</summary>
        public void Bypass() => _bypass?.TrySetResult();

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_bypassed is { } pending)
            {
                if (!pending.IsCompleted) throw new IOException("An earlier write is still pending.");
                _ = pending.Exception;
                _bypassed = null;
            }

            TaskCompletionSource? bypass = null;
            var delivered = false;
            lock (owner._landscapeGate)
            {
                Since = System.Diagnostics.Stopwatch.GetTimestamp();
                owner._laneWatchdogs[lane]?.Begin(stream);
                if (stream == VerticalWriteWatchdog.Audio)
                    _bypass = bypass = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            }

            try
            {
                var write = inner.WriteAsync(buffer, cancellationToken);
                if (bypass is null || write.IsCompleted)
                {
                    await write.ConfigureAwait(false);
                    delivered = true;
                    return;
                }

                var task = write.AsTask();
                if (await Task.WhenAny(task, bypass.Task).ConfigureAwait(false) != task && !task.IsCompleted)
                {
                    _bypassed = task;
                    throw new IOException("The write was bypassed.");
                }

                await task.ConfigureAwait(false);
                delivered = true;
            }
            finally
            {
                lock (owner._landscapeGate)
                {
                    if (delivered) LastDelivered = Since;
                    Since = long.MaxValue;
                    _bypass = null;
                    owner._laneWatchdogs[lane]?.End(stream);
                }
            }
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
