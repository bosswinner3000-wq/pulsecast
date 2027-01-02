namespace PulseCast.App.Capture;

/// <summary>
/// Wall-clock schedule for the capture video pipe.
/// WGC often delivers fewer than the nominal frames per second. Each due slot
/// still emits one frame (the latest captured image) so FFmpeg's <c>-framerate</c>
/// timeline stays on the wall clock instead of counting sparse arrivals.
/// Slots stay on a fixed grid. A late caller is told how many slots it missed so it
/// can fill them, up to <see cref="MaxCatchUpFrames"/> per call. Slots beyond that
/// cap are given up and the grid moves forward.
/// </summary>
public sealed class CaptureFramePacer
{
    /// <summary>Longest stretch of missed output filled in one catch-up.</summary>
    public static readonly TimeSpan DefaultMaxCatchUp = TimeSpan.FromSeconds(1);

    private readonly TimeSpan _period;
    private TimeSpan _next;
    private bool _started;
    private bool _congested;

    private const double CongestedWriteRatio = 0.75;

    public CaptureFramePacer(double framesPerSecond)
        : this(framesPerSecond, DefaultMaxCatchUp)
    {
    }

    public CaptureFramePacer(double framesPerSecond, TimeSpan maxCatchUp)
    {
        if (framesPerSecond <= 0 || double.IsNaN(framesPerSecond) || double.IsInfinity(framesPerSecond))
        {
            throw new ArgumentOutOfRangeException(nameof(framesPerSecond));
        }

        if (maxCatchUp < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(maxCatchUp));
        }

        _period = TimeSpan.FromSeconds(1.0 / framesPerSecond);
        if (_period <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(framesPerSecond));
        }

        MaxCatchUpFrames = (int)Math.Min(int.MaxValue, Math.Round(maxCatchUp.TotalSeconds * framesPerSecond));
    }

    public int MaxCatchUpFrames { get; }

    /// <summary>Test seam: keeps filling missed slots however long the writes take.</summary>
    internal bool IgnoreSlowWrites { get; set; }

    /// <summary>Missed slots to fill before the slot just claimed.</summary>
    public int CatchUpFrames { get; private set; }

    /// <summary>Missed slots beyond the cap, given up when the slot was just claimed.</summary>
    public long SkippedFrames { get; private set; }

    /// <summary>
    /// Zero means emit now and the next slot was scheduled.
    /// A positive value is how long to wait before the next emit.
    /// </summary>
    public TimeSpan DelayUntilEmit(TimeSpan now)
    {
        if (now < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(now));
        }

        if (!_started)
        {
            _started = true;
            _next = now;
        }

        if (now >= _next)
        {
            var missed = (now - _next).Ticks / _period.Ticks;
            CatchUpFrames = (int)Math.Min(missed, MaxCatchUpFrames);
            SkippedFrames = missed - CatchUpFrames;
            _next += TimeSpan.FromTicks((missed + 1) * _period.Ticks);
            return TimeSpan.Zero;
        }

        return _next - now;
    }

    /// <summary>
    /// Decides whether to write the next catch-up frame. Repeats only help while the
    /// reader takes them faster than real time. When writes themselves are the
    /// bottleneck, the remaining repeats are given up so new frames keep flowing.
    /// </summary>
    /// <param name="written">Repeats already written in this burst.</param>
    /// <param name="spent">Time those repeats took to write.</param>
    /// <param name="now">Current time on the clock passed to <see cref="DelayUntilEmit"/>.</param>
    internal bool ContinueCatchUp(int written, TimeSpan spent, TimeSpan now)
    {
        var slow = !IgnoreSlowWrites && written >= 2 && spent.Ticks >= _period.Ticks * written * CongestedWriteRatio;
        if (written >= CatchUpFrames)
        {
            // Slots that passed during a fast burst are filled too, so the new frame
            // lands in the slot in which it is read.
            var room = MaxCatchUpFrames - CatchUpFrames;
            if (written == 0 || slow || room <= 0 || now < _next)
            {
                return false;
            }

            var extra = (int)Math.Min(room, (now - _next).Ticks / _period.Ticks + 1);
            CatchUpFrames += extra;
            _next += TimeSpan.FromTicks(extra * _period.Ticks);
            return true;
        }

        if (written == 0 ? !_congested : !slow)
        {
            return true;
        }

        _congested = true;
        SkippedFrames += CatchUpFrames - written;
        CatchUpFrames = written;
        return false;
    }

    /// <summary>Records how long the write of a new frame took.</summary>
    internal void RecordFreshWrite(TimeSpan spent)
    {
        if (spent.Ticks < _period.Ticks * CongestedWriteRatio)
        {
            _congested = false;
        }
    }

    public TimeSpan Period => _period;

    /// <summary>How late the slot just claimed was, counting any missed slots before it.</summary>
    internal TimeSpan Lateness(TimeSpan now) =>
        now - (_next - TimeSpan.FromTicks((CatchUpFrames + SkippedFrames + 1) * _period.Ticks));

    /// <summary>
    /// Drops the slots missed so far and claims a new slot at <paramref name="now"/>.
    /// Only <paramref name="behind"/> of lateness is kept, to be filled as catch-up.
    /// </summary>
    internal void Reanchor(TimeSpan now, TimeSpan behind)
    {
        Reset();
        DelayUntilEmit(now - behind);
        _next -= _period;
        DelayUntilEmit(now);
    }

    public void Reset()
    {
        _started = false;
        _congested = false;
        CatchUpFrames = 0;
        SkippedFrames = 0;
    }
}
