using System.Diagnostics;
using System.Numerics;

namespace PulseCast.App.Capture;

/// <summary>
/// Tells the video pump to fade from the last shown frame into the new layout.
/// Holds no pixels; each pump keeps its own snapshot in a <see cref="FrameCrossfade"/>.
/// </summary>
internal sealed class TimedFade
{
    internal static readonly TimeSpan DefaultDuration = TimeSpan.FromMilliseconds(500);

    private readonly object _gate = new();
    private Request? _current;
    private long _nextId;

    internal TimeSpan Duration { get; set; } = DefaultDuration;

    /// <summary>Monotonic clock, replaceable in tests.</summary>
    internal Func<TimeSpan> Clock { get; set; } = () => Stopwatch.GetElapsedTime(0);

    internal Request? Current => Volatile.Read(ref _current);

    /// <summary>
    /// Held by the pump from checking for a request through painting layers, so a layout
    /// change cannot land in between. <see cref="Cancel"/> never waits for it.
    /// </summary>
    internal object ComposeGate { get; } = new();

    /// <summary>Asks for a fade. Until <see cref="Release"/>, the pump keeps showing the old frame.</summary>
    internal Request Begin()
    {
        lock (_gate)
        {
            var request = new Request(++_nextId, Clock(), Duration);
            Volatile.Write(ref _current, request);
            return request;
        }
    }

    /// <summary>The new layout is in place, so blending can start.</summary>
    internal void Release(Request request)
    {
        lock (_gate)
        {
            var now = Clock();
            if (now - request.BegunAt >= request.Duration)
            {
                // The hold already ran out, so a pump may have switched. Do not start late.
                request.Expire();
                return;
            }

            request.ReleasedAt = now;
        }
    }

    /// <summary>Ends any fade at once. Privacy off, Cut, and leaving studio mode call this.</summary>
    internal void Cancel()
    {
        lock (_gate)
        {
            Volatile.Write(ref _current, null);
        }
    }

    internal sealed class Request(long id, TimeSpan begunAt, TimeSpan duration)
    {
        private long _releasedTicks = -1;
        private volatile bool _expired;

        public void Expire() => _expired = true;

        public long Id { get; } = id;
        public TimeSpan BegunAt { get; } = begunAt;
        public TimeSpan Duration { get; } = duration;

        public TimeSpan? ReleasedAt
        {
            get
            {
                var ticks = Interlocked.Read(ref _releasedTicks);
                return ticks < 0 ? null : TimeSpan.FromTicks(ticks);
            }
            set => Interlocked.Exchange(ref _releasedTicks, value?.Ticks ?? -1);
        }

        /// <summary>0 shows the old frame, 1 or more the new one. A hold never outlasts the fade length.</summary>
        public double Progress(TimeSpan now)
        {
            if (_expired)
            {
                return 1;
            }

            if (ReleasedAt is { } released)
            {
                return (now - released) / Duration;
            }

            return now - BegunAt < Duration ? 0 : 1;
        }
    }
}

/// <summary>One pump's crossfade state for one canvas. Used only by that pump.</summary>
internal sealed class FrameCrossfade
{
    private byte[]? _from;
    private byte[]? _blend;

    public bool IsActive => _from is not null;

    /// <summary>Copies the frame on screen now. Call before its buffer is overwritten.</summary>
    public void Start(byte[]? shown)
    {
        _from = shown is null ? null : (byte[])shown.Clone();
        _blend = null;
    }

    public void Clear()
    {
        _from = null;
        _blend = null;
    }

    public byte[] Apply(byte[] target, double progress)
    {
        var from = _from;
        if (from is null)
        {
            return target;
        }

        if (progress >= 1 || from.Length != target.Length)
        {
            Clear();
            return target;
        }

        _blend ??= new byte[target.Length];
        Blend(from, target, _blend, (ushort)Math.Clamp((int)(progress * 256), 0, 256));
        return _blend;
    }

    private static void Blend(byte[] from, byte[] to, byte[] output, ushort weight)
    {
        var inverse = (ushort)(256 - weight);
        var i = 0;
        if (Vector.IsHardwareAccelerated)
        {
            var w = new Vector<ushort>(weight);
            var inv = new Vector<ushort>(inverse);
            for (; i <= from.Length - Vector<byte>.Count; i += Vector<byte>.Count)
            {
                Vector.Widen(new Vector<byte>(from, i), out var f0, out var f1);
                Vector.Widen(new Vector<byte>(to, i), out var t0, out var t1);
                var lo = Vector.ShiftRightLogical(f0 * inv + t0 * w, 8);
                var hi = Vector.ShiftRightLogical(f1 * inv + t1 * w, 8);
                Vector.Narrow(lo, hi).CopyTo(output, i);
            }
        }

        for (; i < from.Length; i++)
        {
            output[i] = (byte)((from[i] * inverse + to[i] * weight) >> 8);
        }
    }
}
