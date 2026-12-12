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
}
