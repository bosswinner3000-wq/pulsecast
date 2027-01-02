using PulseCast.EnginePerf;
using Xunit;

namespace PulseCast.App.Tests;

public class EnginePerfStatsTests
{
    [Fact]
    public void Percentile_UsesNearestRank()
    {
        var sorted = Enumerable.Range(1, 100).Select(i => (double)i).ToList();

        Assert.Equal(50, FrameStats.Percentile(sorted, 0.50));
        Assert.Equal(95, FrameStats.Percentile(sorted, 0.95));
    }

    [Fact]
    public void Percentile_SingleSample_ReturnsThatSample()
    {
        Assert.Equal(7, FrameStats.Percentile([7], 0.95));
    }

    [Fact]
    public void Percentile_NoSamples_Throws()
    {
        Assert.Throws<ArgumentException>(() => FrameStats.Percentile([], 0.5));
    }
}
