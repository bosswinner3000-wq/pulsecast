using PulseCast.AvSkew;
using Xunit;

namespace PulseCast.AvSkew.Tests;

public class ToneOnsetTests
{
    [Theory]
    [InlineData(0.0)]
    [InlineData(0.0002)]
    [InlineData(0.002)]
    public void Onsets_IgnoreNoise_AndFindEachBeep(double noise)
    {
        var rng = new Random(3);
        var tone = Enumerable.Range(0, 2000).Select(_ => noise * (0.1 + rng.NextDouble())).ToArray();
        foreach (var at in new[] { 600, 1200, 1800 })
        {
            tone[at - 3] += 0.004; // Encoder pre-echo.
            for (var i = 0; i < 10; i++) tone[at + i] += 0.1;
        }

        var onsets = PeakDetector.DetectToneOnsets(tone);
        Assert.Equal(3, onsets.Count);
        Assert.InRange(onsets[0], 599.9, 600.1);
        Assert.InRange(onsets[2], 1799.9, 1800.1);
    }

    [Fact]
    public void Onset_InsideAWindow_IsPlacedPartway()
    {
        var tone = new double[200];
        tone[100] = 0.03;
        for (var i = 101; i < 110; i++) tone[i] = 0.1;
        Assert.Equal(100.7, Assert.Single(PeakDetector.DetectToneOnsets(tone)), 3);
    }

    [Fact]
    public void AnalyzeRecording_RecoversInjectedLag()
    {
        var luma = new double[600];
        var tone = new double[2000];
        foreach (var t in new[] { 6, 12, 18 })
        {
            luma[t * 30] = luma[t * 30 + 1] = 1;
            for (var i = 0; i < 10; i++) tone[t * 100 + 2 + i] = 0.1;
        }

        var report = RecordingAnalyzer.AnalyzeRecording(luma, 30, tone, 0.01);
        Assert.Equal("PASS", report.Result);
        Assert.Equal(20, report.SkewAtSettlingMs!.Value, 3);
    }
}
