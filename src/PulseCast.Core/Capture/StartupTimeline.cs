namespace PulseCast.App.Capture;

/// <summary>
/// FFmpeg opens both pipes, reads one frame, and then stops reading while it connects
/// to the server and opens the encoder. That wait is not stream time. Until output has
/// flowed steadily, a stalled write restarts the video and audio timelines together,
/// so neither side fills or loses the wait on its own.
/// </summary>
internal sealed class StartupTimeline
{
    /// <summary>A write blocked this long means the encoder is not consuming yet.</summary>
    public static readonly TimeSpan StallLimit = TimeSpan.FromMilliseconds(150);
    /// <summary>Steady output after which stalls are handled as ordinary catch-up.</summary>
    public static readonly TimeSpan SettleAfter = TimeSpan.FromSeconds(2);
    /// <summary>Bounds the phase so an encoder that is slow from the start is still seen.</summary>
    public const int MaxRealignments = 4;

    private TimeSpan? _steadySince;
    private bool _stalled;

    public bool Settling { get; private set; } = true;

    public int Realignments { get; private set; }

    public void RecordWrite(TimeSpan spent, TimeSpan now, bool audioDiscarded = false)
    {
        if (!Settling)
        {
            return;
        }

        if (spent >= StallLimit)
        {
            _stalled = true;
            return;
        }

        _steadySince ??= now;
        if (!audioDiscarded && now - _steadySince >= SettleAfter)
        {
            Settling = false;
        }
    }

    /// <summary>True once after a stalled write, when the timelines should be realigned.</summary>
    public bool TakeRealignment(bool audioDiscarded = false)
    {
        if (!Settling || !(_stalled || audioDiscarded))
        {
            return false;
        }

        _stalled = false;
        _steadySince = null;
        if (Realignments >= MaxRealignments)
        {
            Settling = false;
            return false;
        }

        Realignments++;
        return true;
    }

    public void End() => Settling = false;
}
