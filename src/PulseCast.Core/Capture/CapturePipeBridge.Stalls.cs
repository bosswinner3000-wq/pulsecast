using System.IO.Pipes;

namespace PulseCast.App.Capture;

public sealed partial class CapturePipeBridge
{
    // The composed screen without overlays. Only this pump's compositor writes to it.
    private HeldScreenFrame? _liveHeld;
    private volatile VerticalWriteWatchdog? _landscapeWatchdog;
    private readonly WatchedPipe?[] _watchedPipes = new WatchedPipe?[2];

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
        var watchdog = new VerticalWriteWatchdog(limit, onStall);
        lock (_landscapeGate)
        {
            if (_stopping)
            {
                watchdog.Dispose();
                return;
            }

            if (vertical)
            {
                _verticalWatchdog?.Dispose();
                _verticalWatchdog = watchdog;
                return;
            }

            _landscapeWatchdog?.Dispose();
            _landscapeWatchdog = watchdog;
            // A write blocked before the watch began counts too.
            foreach (var pipe in _watchedPipes) pipe?.Adopt(watchdog);
        }
    }

    private Stream WatchedLandscapePipe(Func<NamedPipeServerStream?> current, int stream)
    {
        var pipe = new WatchedPipe(new ReplaceableLandscapePipe(current), this, stream);
        lock (_landscapeGate) _watchedPipes[stream] = pipe;
        return pipe;
    }

    private sealed class WatchedPipe(Stream inner, CapturePipeBridge owner, int stream) : Stream
    {
        private bool _writing;

        public void Adopt(VerticalWriteWatchdog watchdog)
        {
            if (_writing) watchdog.Begin(stream);
        }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            lock (owner._landscapeGate)
            {
                _writing = true;
                owner._landscapeWatchdog?.Begin(stream);
            }

            try
            {
                await inner.WriteAsync(buffer, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                lock (owner._landscapeGate)
                {
                    _writing = false;
                    owner._landscapeWatchdog?.End(stream);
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
