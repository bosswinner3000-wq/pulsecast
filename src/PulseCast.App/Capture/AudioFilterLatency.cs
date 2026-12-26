namespace PulseCast.App.Capture;

/// <summary>
/// Declared processing delay (ms) for built-in Milestone 4.1/4.2 filters.
/// The mixer delays only the earlier channel by the declared budget difference
/// so a filtered mic is not late relative to desktop. These are honest fixed
/// budgets for the soft gate / EQ / compressor — not measured latency and not a
/// VST look-ahead rack.
/// </summary>
public static class AudioFilterLatency
{
    /// <summary>Soft noise gate envelope settle budget.</summary>
    public const double NoiseReductionMs = 8.0;

    /// <summary>Light one-pole EQ group-delay budget.</summary>
    public const double EqMs = 1.0;

    /// <summary>Peak compressor envelope budget.</summary>
    public const double CompressorMs = 2.0;
}
