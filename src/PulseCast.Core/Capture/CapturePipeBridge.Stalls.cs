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
    /// When one encoder stops reading audio, the other gets no audio and stops reading
    /// video. Only the lane whose write blocked first is ended. The other gets a fresh limit.
    /// </summary>
    private void OnLaneStall(int lane, VerticalWriteWatchdog watchdog, TimeSpan limit, Action onStall)
    {
        lock (_landscapeGate)
        {
            if (_stopping || !ReferenceEquals(_laneWatchdogs[lane], watchdog)) return;
            var other = 1 - lane;
            if (_laneWatches[other] is { } watch)
            {
                var theirs = OldestWrite(other);
                if (theirs < OldestWrite(lane))
                {
                    ArmLane(lane, limit, onStall);
                    return;
                }

                ArmLane(other, watch.Limit, watch.OnStall);
            }

            _laneWatches[lane] = null;
        }

        onStall();
    }

    private long OldestWrite(int lane) =>
        Math.Min(_watchedPipes[lane, 0]?.Since ?? long.MaxValue, _watchedPipes[lane, 1]?.Since ?? long.MaxValue);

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
        public long Since { get; private set; } = long.MaxValue;

        public void Adopt(VerticalWriteWatchdog watchdog)
        {
            if (Since != long.MaxValue) watchdog.Begin(stream);
        }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            lock (owner._landscapeGate)
            {
                Since = System.Diagnostics.Stopwatch.GetTimestamp();
                owner._laneWatchdogs[lane]?.Begin(stream);
            }

            try
            {
                await inner.WriteAsync(buffer, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                lock (owner._landscapeGate)
                {
                    Since = long.MaxValue;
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
