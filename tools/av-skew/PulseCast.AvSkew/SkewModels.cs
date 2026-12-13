namespace PulseCast.AvSkew;

/// <summary>One flash↔beep pairing measured on a receiver recording.</summary>
public sealed record SkewSample(
    double VideoTimeSec,
    double AudioTimeSec,
    double SkewMs);

/// <summary>Acceptance targets from issue #5 / MILESTONE-1.3.</summary>
/// <remarks>
/// Drift (first pair → last pair) allows one video frame @ 30 fps (33.3 ms decode step),
/// so <see cref="MaxSkewChangeMs"/> defaults to 33 ms (was 10 ms).
/// Absolute skew after settle remains ≤ 50 ms.
/// </remarks>
public sealed record SkewTargets(
    double AbsSkewLimitMs = 50.0,
    double SettlingSec = 5.0,
    double MaxSkewChangeMs = 33.0);

/// <summary>Report for soak / short probe.</summary>
public sealed class SkewReport
{
    public required string Mode { get; init; }
    public required string Result { get; init; }
    public string? Reason { get; init; }
    public double? SkewAtSettlingMs { get; init; }
    public double? InitialSkewMs { get; init; }
    public double? FinalSkewMs { get; init; }
    public double? SkewChangeMs { get; init; }
    public double AbsSkewLimitMs { get; init; } = 50;
    public double SettlingSec { get; init; } = 5;
    public double MaxSkewChangeMs { get; init; } = 33;
    /// <summary>Video sample period used for flash timing (ms). ~33.3 at 30 fps decode.</summary>
    public double? VideoSamplePeriodMs { get; set; }
    /// <summary>Audio RMS window period used for beep timing (ms). Default 10.</summary>
    public double? AudioSamplePeriodMs { get; set; }
    public int PairCount { get; init; }
    public IReadOnlyList<SkewSample> Samples { get; init; } = [];
    public DateTimeOffset Local { get; init; } = DateTimeOffset.Now;
}
