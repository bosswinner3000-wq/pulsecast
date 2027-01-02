namespace PulseCast.App.Capture;

/// <summary>
/// Wall-clock schedule for the capture video pipe.
/// WGC often delivers fewer than the nominal frames per second. Each due slot
/// still emits one frame (the latest captured image) so FFmpeg's <c>-framerate</c>
/// timeline stays on the wall clock instead of counting sparse arrivals.
/// A late caller emits once and waits a full period; it does not burst to catch up.
/// </summary>
public sealed class CaptureFramePacer
{
    private readonly TimeSpan _period;
    private TimeSpan _next;
    private bool _started;

    public CaptureFramePacer(double framesPerSecond)
    {
        if (framesPerSecond <= 0 || double.IsNaN(framesPerSecond) || double.IsInfinity(framesPerSecond))
        {
            throw new ArgumentOutOfRangeException(nameof(framesPerSecond));
        }

        _period = TimeSpan.FromSeconds(1.0 / framesPerSecond);
        if (_period <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(framesPerSecond));
        }
    }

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
            var scheduled = _next + _period;
            _next = scheduled > now ? scheduled : now + _period;
            return TimeSpan.Zero;
        }

        return _next - now;
    }

    /// <summary>Time left before the next slot, without claiming it.</summary>
    public TimeSpan TimeUntilDue(TimeSpan now) => _started && now < _next ? _next - now : TimeSpan.Zero;

    public void Reset() => _started = false;
}
