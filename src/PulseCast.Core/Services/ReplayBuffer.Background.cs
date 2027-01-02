using System.Diagnostics;

namespace PulseCast.App.Services;

/// <summary>
/// Background encoding for live frames. The video loop only copies a frame into a
/// one-frame slot; a worker encodes the newest one and drops any it missed. When one
/// worker keeps falling behind, a second one helps and frames are still stored in order.
/// </summary>
public sealed partial class ReplayBuffer
{
    private const int MaxResampledFrames = 9000;
    private static readonly TimeSpan SaveDrainTimeout = TimeSpan.FromSeconds(1);
    private static readonly long ClockStart = Stopwatch.GetTimestamp();

    private const int DropsBeforeSecondWorker = 3;
    private static readonly TimeSpan DropWindow = TimeSpan.FromSeconds(2);

    private PendingFrame? _pending;
    private byte[]? _pendingBuffer;
    private readonly Stack<byte[]> _spareBuffers = new();
    private readonly Stack<ReplayJpegEncoder> _spareEncoders = new();
    private readonly List<EncodeJob> _jobs = new(2);
    private int _workers;
    private int _drops;
    private TimeSpan _firstDrop;
    private bool _secondWorkerAllowed;
    private long _queuedCount;
    private long _finishedCount;

    private bool _hasTimedFrames;
    private double _timedFrameRate = 30;
    private bool _tailOpen;
    private TimeSpan _tailTime;
    private int _tailTimeline;
    private int _timeline;
    private readonly Dictionary<int, TimeSpan> _endedTimelines = new();

    /// <summary>Test hook for the clock that times live frames.</summary>
    internal Func<TimeSpan>? ClockForTests { get; set; }

    /// <summary>Most frames encoded at once. A second worker starts only after repeated drops.</summary>
    internal int MaxEncodeWorkers { get; set; } = Environment.ProcessorCount >= 4 ? 2 : 1;

    internal bool SecondWorkerAllowed
    {
        get { lock (_gate) return _secondWorkerAllowed; }
    }

    /// <summary>Read before copying a live frame and pass to <see cref="QueueFrame"/>.</summary>
    internal int Epoch => Volatile.Read(ref _epoch);

    /// <summary>
    /// Copies a live frame for background encoding and returns at once. The frame is
    /// dropped if the buffer was flushed, disabled, or disposed since <paramref name="epoch"/>.
    /// </summary>
    internal void QueueFrame(ReadOnlySpan<byte> bgra, int width, int height, TimeSpan nominalDuration, int epoch)
    {
        if (width <= 0 || height <= 0 || nominalDuration <= TimeSpan.Zero)
        {
            return;
        }

        var bytes = (long)width * height * 4;
        if (bgra.Length < bytes)
        {
            return;
        }

        lock (_gate)
        {
            if (!IsEnabled || _disposed || epoch != _epoch)
            {
                return;
            }

            if (_pendingBuffer is null || _pendingBuffer.Length < bytes)
            {
                _pendingBuffer = new byte[bytes];
            }

            var now = Now();
            if (_pending is not null && !_secondWorkerAllowed && MaxEncodeWorkers > 1)
            {
                if (_drops == 0 || now - _firstDrop > DropWindow)
                {
                    _drops = 0;
                    _firstDrop = now;
                }

                _secondWorkerAllowed = ++_drops >= DropsBeforeSecondWorker;
            }

            bgra[..(int)bytes].CopyTo(_pendingBuffer);
            _pending = new PendingFrame(width, height, nominalDuration, now, epoch, _timeline, ++_queuedCount);
            if (_workers < (_secondWorkerAllowed ? MaxEncodeWorkers : 1))
            {
                _workers++;
                _ = Task.Run(EncodeLoop);
            }
        }
    }

    /// <summary>Ends the current run of live frames so idle time after a stop is not counted.</summary>
    internal void EndTimeline()
    {
        lock (_gate)
        {
            var now = Now();
            ExtendTailUnlocked(now);
            if (_workers > 0)
            {
                _endedTimelines[_timeline] = now;
            }

            _timeline++;
        }
    }

    internal bool WaitForPendingEncodes(TimeSpan timeout)
    {
        lock (_gate)
        {
            return WaitForPendingEncodesUnlocked(timeout);
        }
    }

    /// <summary>
    /// The muxer plays every frame for the same time, so repeat frames on a fixed grid
    /// to keep each one's real duration.
    /// </summary>
    internal static ReplayJpegFrame[] ResampleToConstantRate(ReplayJpegFrame[] frames, double frameRate)
    {
        var total = frames.Sum(f => f.Duration.TotalSeconds);
        if (total <= 0)
        {
            return frames;
        }

        var rate = Math.Min(Math.Clamp(frameRate, 1, 30), MaxResampledFrames / total);
        var count = Math.Max(1, (int)Math.Round(total * rate));
        var step = TimeSpan.FromSeconds(total / count);
        var result = new ReplayJpegFrame[count];
        var index = 0;
        var end = frames[0].Duration.TotalSeconds;
        for (var i = 0; i < count; i++)
        {
            // Sample the middle of each slot so small timing jitter does not duplicate frames.
            var at = (i + 0.5) * total / count;
            while (index < frames.Length - 1 && end <= at)
            {
                end += frames[++index].Duration.TotalSeconds;
            }

            result[i] = frames[index] with { Duration = step };
        }

        return result;
    }

    private TimeSpan Now() => ClockForTests?.Invoke() ?? Stopwatch.GetElapsedTime(ClockStart);

    private bool WaitForPendingEncodesUnlocked(TimeSpan timeout)
    {
        var target = _queuedCount;
        var started = Stopwatch.GetTimestamp();
        while (_finishedCount < target)
        {
            var left = timeout - Stopwatch.GetElapsedTime(started);
            if (left <= TimeSpan.Zero || !Monitor.Wait(_gate, left))
            {
                return _finishedCount >= target;
            }
        }

        return true;
    }

    private void EncodeLoop()
    {
        while (true)
        {
            EncodeJob job;
            ReplayJpegEncoder? encoder;
            lock (_gate)
            {
                if (_pending is not { } next || _pendingBuffer is null)
                {
                    if (--_workers == 0)
                    {
                        _endedTimelines.Clear();
                        if (_disposed)
                        {
                            ReleaseEncoderUnlocked();
                        }
                    }

                    Monitor.PulseAll(_gate);
                    return;
                }

                job = new EncodeJob(next, _pendingBuffer);
                _jobs.Add(job);
                _pending = null;
                _spareBuffers.TryPop(out _pendingBuffer);
                _spareEncoders.TryPop(out encoder);
            }

            var frame = job.Frame;
            byte[]? jpeg = null;
            try
            {
                BeforeEncodeForTests?.Invoke();
                encoder ??= new ReplayJpegEncoder();
                jpeg = encoder.Encode(job.Buffer, frame.Width, frame.Height);
            }
            catch
            {
                // A failed replay frame must never affect the live stream.
            }

            lock (_gate)
            {
                if (encoder is not null)
                {
                    _spareEncoders.Push(encoder);
                }

                if (IsEnabled && !_disposed)
                {
                    _spareBuffers.Push(job.Buffer);
                }

                job.Jpeg = jpeg;
                job.Done = true;
                while (_jobs.Count > 0 && _jobs[0].Done)
                {
                    var done = _jobs[0];
                    _jobs.RemoveAt(0);
                    if (done.Jpeg is not null && IsEnabled && !_disposed && done.Frame.Epoch == _epoch)
                    {
                        AppendTimedUnlocked(done.Jpeg, done.Frame);
                    }

                    _finishedCount = Math.Max(_finishedCount, done.Frame.Sequence);
                }

                Monitor.PulseAll(_gate);
            }
        }
    }

    private void AppendTimedUnlocked(byte[] jpeg, PendingFrame frame)
    {
        if (_tailOpen && _tailTimeline == frame.Timeline)
        {
            SetTailDurationUnlocked(frame.Time - _tailTime);
        }

        _hasTimedFrames = true;
        _timedFrameRate = 1 / frame.Nominal.TotalSeconds;
        AppendUnlocked(new ReplayJpegFrame(jpeg, frame.Nominal, frame.Width, frame.Height));
        _tailOpen = true;
        _tailTime = frame.Time;
        _tailTimeline = frame.Timeline;

        if (_endedTimelines.TryGetValue(frame.Timeline, out var ended) && ended - frame.Time > frame.Nominal)
        {
            SetTailDurationUnlocked(ended - frame.Time);
            TrimUnlocked();
        }
    }

    private void ExtendTailUnlocked(TimeSpan until)
    {
        if (_tailOpen && _tailTimeline == _timeline && _chunks.Count > 0 && until - _tailTime > _chunks[^1].Duration)
        {
            SetTailDurationUnlocked(until - _tailTime);
            TrimUnlocked();
        }
    }

    private void SetTailDurationUnlocked(TimeSpan duration)
    {
        if (_chunks.Count == 0)
        {
            return;
        }

        // A static screen can hold one frame longer than the whole window.
        var limit = TimeSpan.FromSeconds(Seconds);
        var clamped = duration > limit ? limit : duration < TimeSpan.FromMilliseconds(1) ? TimeSpan.FromMilliseconds(1) : duration;
        var tail = _chunks[^1];
        _bufferedSeconds += clamped.TotalSeconds - tail.Duration.TotalSeconds;
        _chunks[^1] = tail with { Duration = clamped };
    }

    private void AppendUnlocked(ReplayJpegFrame frame)
    {
        if (frame.Jpeg.Length > MaxBufferedBytes)
        {
            return;
        }

        _chunks.Add(frame);
        _bufferedBytes += frame.Jpeg.Length;
        _bufferedSeconds += frame.Duration.TotalSeconds;
        TrimUnlocked();
    }

    private void ClearPendingUnlocked()
    {
        if (_pending is not null)
        {
            _pending = null;
            _finishedCount = _queuedCount;
            Monitor.PulseAll(_gate);
        }

        _tailOpen = false;
        _hasTimedFrames = false;
        _endedTimelines.Clear();
        if (!IsEnabled)
        {
            _pendingBuffer = null;
            _spareBuffers.Clear();
            _drops = 0;
            _secondWorkerAllowed = false;
        }
    }

    private void ReleaseEncoderUnlocked()
    {
        while (_spareEncoders.TryPop(out var encoder))
        {
            encoder.Dispose();
        }
    }

    private sealed class EncodeJob(PendingFrame frame, byte[] buffer)
    {
        public PendingFrame Frame { get; } = frame;
        public byte[] Buffer { get; } = buffer;
        public byte[]? Jpeg { get; set; }
        public bool Done { get; set; }
    }

    private readonly record struct PendingFrame(
        int Width, int Height, TimeSpan Nominal, TimeSpan Time, int Epoch, int Timeline, long Sequence);
}
