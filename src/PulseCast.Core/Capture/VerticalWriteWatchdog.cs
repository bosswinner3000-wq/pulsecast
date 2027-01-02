using System.Diagnostics;

namespace PulseCast.App.Capture;

/// <summary>
/// Both lanes share the capture pumps, so a vertical encoder that stays alive but stops
/// reading would hold up landscape too. When one vertical write waits too long, this
/// reports the stall once so the owner can end that encoder and release the write.
/// </summary>
internal sealed class VerticalWriteWatchdog : IDisposable
{
    private readonly long _limitTicks;
    private readonly Action _onStall;
    private readonly Timer _timer;
    private readonly long[] _started = new long[2];
    private int _fired;

    public const int Video = 0;
    public const int Audio = 1;

    public VerticalWriteWatchdog(TimeSpan limit, Action onStall)
    {
        _limitTicks = (long)(limit.TotalSeconds * Stopwatch.Frequency);
        _onStall = onStall;
        var period = TimeSpan.FromMilliseconds(Math.Clamp(limit.TotalMilliseconds / 4, 20, 1000));
        _timer = new Timer(_ => Check(), null, period, period);
    }

    public void Begin(int stream) => Interlocked.Exchange(ref _started[stream], Stopwatch.GetTimestamp());

    public void End(int stream) => Interlocked.Exchange(ref _started[stream], 0);

    private void Check()
    {
        var now = Stopwatch.GetTimestamp();
        for (var i = 0; i < _started.Length; i++)
        {
            var started = Interlocked.Read(ref _started[i]);
            if (started != 0 && now - started > _limitTicks && Interlocked.Exchange(ref _fired, 1) == 0)
            {
                try { _onStall(); } catch { /* A timer callback must not throw. */ }
            }
        }
    }

    public void Dispose()
    {
        Interlocked.Exchange(ref _fired, 1);
        _timer.Dispose();
    }
}
