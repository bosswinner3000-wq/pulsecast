namespace PulseCast.App.Capture;

/// <summary>Stopwatch-based monotonic clock for capture timestamps (100-ns ticks).</summary>
public sealed class CaptureMonotonicClock
{
    private readonly long _startTimestamp;
    private readonly double _tickFrequency;

    public CaptureMonotonicClock()
    {
        _startTimestamp = System.Diagnostics.Stopwatch.GetTimestamp();
        _tickFrequency = System.Diagnostics.Stopwatch.Frequency;
    }

    /// <summary>Ticks since clock construction (1 tick = 100 ns, same as TimeSpan).</summary>
    public long Timestamp100Ns()
    {
        var delta = System.Diagnostics.Stopwatch.GetTimestamp() - _startTimestamp;
        return (long)(delta * (10_000_000.0 / _tickFrequency));
    }
}
