using PulseCast.AvSkew;
using Xunit;

namespace PulseCast.AvSkew.Tests;

public class PeakDetectorTests
{
    [Fact]
    public void DetectRisingEdges_FindsThresholdCrossings_WithRefractory()
    {
        // low ... spike ... low ... spike (second spike inside refractory ignored, third kept)
        var series = new double[]
        {
            0.1, 0.1, 0.9, 0.9, 0.1, 0.1, 0.95, 0.1, 0.1, 0.1, 0.1, 0.1, 0.92, 0.1
        };

        // After edge @2, nextAllowed=6 → spike @6 counted; after that nextAllowed=10 → @12 counted.
        var edges = PeakDetector.DetectRisingEdges(series, threshold: 0.75, refractorySamples: 4);
        Assert.Equal(new[] { 2, 6, 12 }, edges);

        var stricter = PeakDetector.DetectRisingEdges(series, threshold: 0.75, refractorySamples: 5);
        Assert.Equal(new[] { 2, 12 }, stricter);
    }

    [Fact]
    public void DetectRisingEdges_Empty_ReturnsEmpty()
    {
        Assert.Empty(PeakDetector.DetectRisingEdges([], 0.5, 1));
    }

    [Fact]
    public void DetectRelativeJumps_FindsBaselineJump_BelowAbsoluteThreshold()
    {
        var series = new double[60];
        Array.Fill(series, 0.05);
        series[40] = 0.28; // quarter-frame-ish flash mean
        series[41] = 0.27;

        Assert.Empty(PeakDetector.DetectRisingEdges(series, threshold: 0.75, refractorySamples: 4));
        var jumps = PeakDetector.DetectRelativeJumps(series, minJump: 0.12, baselineWindow: 30, refractorySamples: 4);
        Assert.Equal(new[] { 40 }, jumps);
    }
}
