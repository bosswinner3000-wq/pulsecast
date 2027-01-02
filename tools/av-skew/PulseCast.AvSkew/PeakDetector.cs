namespace PulseCast.AvSkew;

/// <summary>
/// Detect rising-edge peaks in a 1-D series (luma means or audio energy).
/// Honest, deterministic; no ML. Tuned for bright flash / short beep markers.
/// </summary>
public static class PeakDetector
{
    /// <summary>
    /// Returns sample indices where the series crosses from below <paramref name="threshold"/>
    /// to at or above it, with a refractory period so one flash/beep is one event.
    /// </summary>
    public static IReadOnlyList<int> DetectRisingEdges(
        IReadOnlyList<double> series,
        double threshold,
        int refractorySamples)
    {
        if (series.Count == 0)
        {
            return [];
        }

        if (refractorySamples < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(refractorySamples));
        }

        var edges = new List<int>();
        var nextAllowed = 0;
        var wasBelow = series[0] < threshold;

        for (var i = 1; i < series.Count; i++)
        {
            var above = series[i] >= threshold;
            if (wasBelow && above && i >= nextAllowed)
            {
                edges.Add(i);
                nextAllowed = i + refractorySamples;
            }

            wasBelow = !above;
        }

        return edges;
    }

    /// <summary>
    /// Detect jumps above a rolling baseline (median of the prior <paramref name="baselineWindow"/> samples).
    /// Used for flash markers that may occupy only a fraction of the captured frame
    /// (absolute full-frame thresholds like 0.75 miss quarter-frame flashes).
    /// </summary>
    public static IReadOnlyList<int> DetectRelativeJumps(
        IReadOnlyList<double> series,
        double minJump,
        int baselineWindow,
        int refractorySamples)
    {
        if (series.Count == 0)
        {
            return [];
        }

        if (minJump < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(minJump));
        }

        if (baselineWindow < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(baselineWindow));
        }

        if (refractorySamples < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(refractorySamples));
        }

        var edges = new List<int>();
        var nextAllowed = 0;
        var window = new List<double>(baselineWindow);

        for (var i = 0; i < series.Count; i++)
        {
            if (window.Count >= Math.Max(3, baselineWindow / 4) && i >= nextAllowed)
            {
                var baseline = Median(window);
                var jump = series[i] - baseline;
                var prev = i > 0 ? series[i - 1] : baseline;
                // Rising relative edge: clear jump vs baseline and vs previous sample.
                if (jump >= minJump && series[i] - prev >= minJump * 0.5)
                {
                    edges.Add(i);
                    nextAllowed = i + refractorySamples;
                }
            }

            window.Add(series[i]);
            if (window.Count > baselineWindow)
            {
                window.RemoveAt(0);
            }
        }

        return edges;
    }

    /// <summary>Tone magnitude below which nothing counts as a beep (about -60 dBFS).</summary>
    public const double MinToneMagnitude = 0.0005;

    /// <summary>
    /// Finds where each beep starts in raw tone magnitudes. A beep must stand well above
    /// the sound before it, and its start is where it reaches half of its own peak.
    /// Ratios over near-silence are avoided, because noise alone makes those jump.
    /// </summary>
    public static IReadOnlyList<double> DetectToneOnsets(
        IReadOnlyList<double> magnitudes,
        int baselineWindow = 40,
        int lookahead = 10,
        int refractorySamples = 30)
    {
        var onsets = new List<double>();
        var window = new double[baselineWindow];
        for (var i = baselineWindow / 2; i < magnitudes.Count; i++)
        {
            var value = magnitudes[i];
            if (value < MinToneMagnitude)
            {
                continue;
            }

            var count = Math.Min(baselineWindow, i);
            for (var k = 0; k < count; k++)
            {
                window[k] = magnitudes[i - 1 - k];
            }

            Array.Sort(window, 0, count);
            var baseline = window[count / 2];
            if (value < baseline * 8 + MinToneMagnitude)
            {
                continue;
            }

            var peak = value;
            var end = Math.Min(magnitudes.Count, i + lookahead);
            for (var k = i + 1; k < end; k++)
            {
                peak = Math.Max(peak, magnitudes[k]);
            }

            if (peak < baseline * 16)
            {
                continue;
            }

            var onset = i;
            while (onset < end - 1 && magnitudes[onset] < peak / 2)
            {
                onset++;
            }

            // A beep that began partway through the previous window left a fraction there.
            var before = onset > 0 ? Math.Clamp((magnitudes[onset - 1] - baseline) / (peak - baseline), 0, 0.5) : 0;
            var within = Math.Clamp((magnitudes[onset] - baseline) / (peak - baseline), 0.5, 1);
            onsets.Add(before > 0.1 ? onset - before : onset + (1 - within));
            i = onset + refractorySamples;
        }

        return onsets;
    }

    private static double Median(List<double> values)
    {
        var sorted = values.OrderBy(static v => v).ToArray();
        var mid = sorted.Length / 2;
        return sorted.Length % 2 == 0
            ? (sorted[mid - 1] + sorted[mid]) * 0.5
            : sorted[mid];
    }
}
