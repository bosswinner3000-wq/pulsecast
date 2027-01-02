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
    /// Moves the claimed slot forward over slots missed while catching up, within what
    /// is left of the cap, so the next new frame still lands at its real time.
    /// </summary>
    internal int ExtendCatchUp(TimeSpan now)
    {
        var room = MaxCatchUpFrames - CatchUpFrames;
        if (!_started || room <= 0 || now < _next)
        {
            return 0;
        }

        var extra = (int)Math.Min(room, (now - _next).Ticks / _period.Ticks + 1);
        CatchUpFrames += extra;
        _next += TimeSpan.FromTicks(extra * _period.Ticks);
        return extra;
    }

    public void Reset()
    {
        _started = false;
        CatchUpFrames = 0;
        SkippedFrames = 0;
    }
}
