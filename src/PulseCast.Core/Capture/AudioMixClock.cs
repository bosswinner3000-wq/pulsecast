namespace PulseCast.App.Capture;

/// <summary>
/// The single clock that paces mixed audio: one 10 ms quantum for every 10 ms elapsed,
/// however the sources deliver their packets.
/// </summary>
internal sealed class AudioMixClock
{
    public const long QuantumTicks = 100_000; // 10 ms in 100 ns ticks

    private long _origin;
    private long _emitted;

    /// <summary>Time at which the last claimed quantum fell due.</summary>
    public long Position => _origin + _emitted * QuantumTicks;

    public void Restart(long now)
    {
        _origin = now;
        _emitted = 0;
    }

    /// <summary>
    /// Claims the quanta due by <paramref name="now"/>. At most <paramref name="maxBurst"/>
    /// are returned; older ones are skipped and reported in <paramref name="skipped"/>.
    /// </summary>
    public int Claim(long now, int maxBurst, out long skipped)
    {
        var due = (now - _origin) / QuantumTicks - _emitted;
        skipped = 0;
        if (due <= 0)
        {
            return 0;
        }

        _emitted += due;
        if (due > maxBurst)
        {
            skipped = due - maxBurst;
            return maxBurst;
        }

        return (int)due;
    }
}
