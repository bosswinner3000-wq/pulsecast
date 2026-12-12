namespace PulseCast.AvSkew;

/// <summary>
/// Pairs video flash times with audio beep times and scores #5 skew targets.
/// SkewMs = (audioTime - videoTime) * 1000 — positive means audio late vs video.
/// </summary>
public static class SkewMatcher
{
    public static IReadOnlyList<SkewSample> PairNearest(
        IReadOnlyList<double> videoFlashSec,
        IReadOnlyList<double> audioBeepSec,
        double maxPairDeltaSec = 0.25)
    {
        var samples = new List<SkewSample>();
        var usedAudio = new bool[audioBeepSec.Count];

        foreach (var v in videoFlashSec)
        {
            var bestIdx = -1;
            var bestAbs = double.PositiveInfinity;
            for (var i = 0; i < audioBeepSec.Count; i++)
            {
                if (usedAudio[i])
                {
                    continue;
                }

                var delta = Math.Abs(audioBeepSec[i] - v);
                if (delta <= maxPairDeltaSec && delta < bestAbs)
                {
                    bestAbs = delta;
                    bestIdx = i;
                }
            }

            if (bestIdx < 0)
            {
                continue;
            }

            usedAudio[bestIdx] = true;
            var a = audioBeepSec[bestIdx];
            samples.Add(new SkewSample(v, a, (a - v) * 1000.0));
        }

        return samples;
    }

    public static SkewReport Evaluate(IReadOnlyList<SkewSample> samples, SkewTargets? targets = null, string mode = "av-sync")
    {
        targets ??= new SkewTargets();
        if (samples.Count == 0)
        {
            return new SkewReport
            {
                Mode = mode,
                Result = "NOT RUN",
                Reason = "No flash/beep pairs detected in recording; cannot claim PASS.",
                AbsSkewLimitMs = targets.AbsSkewLimitMs,
                SettlingSec = targets.SettlingSec,
                MaxSkewChangeMs = targets.MaxSkewChangeMs,
                PairCount = 0,
                Samples = samples
            };
        }

        var ordered = samples.OrderBy(s => s.VideoTimeSec).ToList();
        var afterSettle = ordered.Where(s => s.VideoTimeSec >= targets.SettlingSec).ToList();
        if (afterSettle.Count == 0)
        {
            return new SkewReport
            {
                Mode = mode,
                Result = "NOT RUN",
                Reason = $"No pairs at or after settling window ({targets.SettlingSec} s).",
                AbsSkewLimitMs = targets.AbsSkewLimitMs,
                SettlingSec = targets.SettlingSec,
                MaxSkewChangeMs = targets.MaxSkewChangeMs,
                PairCount = ordered.Count,
                Samples = ordered,
                InitialSkewMs = ordered[0].SkewMs,
                FinalSkewMs = ordered[^1].SkewMs,
                SkewChangeMs = ordered[^1].SkewMs - ordered[0].SkewMs
            };
        }

        var settlingSample = afterSettle[0];
        var initial = settlingSample.SkewMs;
        var final = afterSettle[^1].SkewMs;
        var change = final - initial;
        var absOk = Math.Abs(settlingSample.SkewMs) <= targets.AbsSkewLimitMs;
        var changeOk = Math.Abs(change) <= targets.MaxSkewChangeMs;
        // Also require every post-settle sample within abs bound (honest soak).
        var allAbsOk = afterSettle.All(s => Math.Abs(s.SkewMs) <= targets.AbsSkewLimitMs);

        string result;
        string? reason = null;
        if (absOk && changeOk && allAbsOk)
        {
            result = "PASS";
        }
        else
        {
            result = "FAIL";
            reason =
                $"abs@settle={settlingSample.SkewMs:F2}ms (limit {targets.AbsSkewLimitMs}); " +
                $"Δ={change:F2}ms (limit {targets.MaxSkewChangeMs}); allAbsOk={allAbsOk}";
        }

        return new SkewReport
        {
            Mode = mode,
            Result = result,
            Reason = reason,
            SkewAtSettlingMs = settlingSample.SkewMs,
            InitialSkewMs = initial,
            FinalSkewMs = final,
            SkewChangeMs = change,
            AbsSkewLimitMs = targets.AbsSkewLimitMs,
            SettlingSec = targets.SettlingSec,
            MaxSkewChangeMs = targets.MaxSkewChangeMs,
            PairCount = ordered.Count,
            Samples = ordered
        };
    }
}
