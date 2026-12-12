using PulseCast.AvSkew;
using Xunit;

namespace PulseCast.AvSkew.Tests;

public class SkewMatcherTests
{
    [Fact]
    public void PairNearest_ComputesPositiveSkewWhenAudioLate()
    {
        var video = new[] { 5.0, 10.0, 15.0 };
        var audio = new[] { 5.020, 10.018, 15.022 }; // ~20 ms late
        var pairs = SkewMatcher.PairNearest(video, audio);
        Assert.Equal(3, pairs.Count);
        Assert.All(pairs, p => Assert.InRange(p.SkewMs, 15, 25));
    }

    [Fact]
    public void Evaluate_Pass_WhenWithinIssue5Bounds()
    {
        var samples = new[]
        {
            new SkewSample(5.0, 5.010, 10),
            new SkewSample(65.0, 65.012, 12),
            new SkewSample(3600.0, 3600.015, 15)
        };

        var report = SkewMatcher.Evaluate(samples, new SkewTargets(), mode: "unit");
        Assert.Equal("PASS", report.Result);
        Assert.Equal(10, report.SkewAtSettlingMs);
        Assert.Equal(5, report.SkewChangeMs); // 15 - 10
    }

    [Fact]
    public void Evaluate_Fail_WhenAbsSkewExceeds50ms()
    {
        var samples = new[]
        {
            new SkewSample(5.0, 5.080, 80),
            new SkewSample(60.0, 60.082, 82)
        };

        var report = SkewMatcher.Evaluate(samples);
        Assert.Equal("FAIL", report.Result);
    }

    [Fact]
    public void Evaluate_Pass_WhenSkewChangeWithinOneFrame33ms()
    {
        // Dev 1.3 take1 drift −26.67 ms must pass under ≤33 ms (one frame @ 30 fps).
        var samples = new[]
        {
            new SkewSample(5.0, 5.005, 5),
            new SkewSample(3600.0, 3600.030, 30) // Δ = 25 ms
        };

        var report = SkewMatcher.Evaluate(samples);
        Assert.Equal("PASS", report.Result);
        Assert.Equal(25, report.SkewChangeMs);
        Assert.Equal(33, report.MaxSkewChangeMs);
    }

    [Fact]
    public void Evaluate_Fail_WhenSkewChangeExceeds33ms()
    {
        var samples = new[]
        {
            new SkewSample(5.0, 5.005, 5),
            new SkewSample(3600.0, 3600.045, 45) // Δ = 40 ms > one frame
        };

        var report = SkewMatcher.Evaluate(samples);
        Assert.Equal("FAIL", report.Result);
        Assert.Equal(40, report.SkewChangeMs);
    }

    [Fact]
    public void Evaluate_NotRun_WhenNoPairs()
    {
        var report = SkewMatcher.Evaluate([]);
        Assert.Equal("NOT RUN", report.Result);
    }
}
