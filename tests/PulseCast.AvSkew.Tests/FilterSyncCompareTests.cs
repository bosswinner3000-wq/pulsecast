using PulseCast.AvSkew;
using Xunit;

namespace PulseCast.AvSkew.Tests;

/// <summary>Milestone 4.2 — reuse 1.3 skew matcher for filters on/off probes.</summary>
public class FilterSyncCompareTests
{
    [Fact]
    public void Compare_Pass_WhenBothLegsWithinIssue5Bounds()
    {
        var off = new[]
        {
            new SkewSample(5.0, 5.008, 8),
            new SkewSample(65.0, 65.010, 10)
        };
        var on = new[]
        {
            new SkewSample(5.0, 5.012, 12),
            new SkewSample(65.0, 65.015, 15)
        };

        var report = FilterSyncCompare.Compare(off, on);
        Assert.Equal("PASS", report.FiltersOff.Result);
        Assert.Equal("PASS", report.FiltersOn.Result);
        Assert.StartsWith("PASS", report.Summary);
        Assert.Equal(FilterSyncCompare.FiltersOffMode, report.FiltersOff.Mode);
        Assert.Equal(FilterSyncCompare.FiltersOnMode, report.FiltersOn.Mode);
    }

    [Fact]
    public void Compare_Fail_WhenFiltersOnExceedsAbsSkew()
    {
        var off = new[]
        {
            new SkewSample(5.0, 5.010, 10),
            new SkewSample(60.0, 60.012, 12)
        };
        var on = new[]
        {
            new SkewSample(5.0, 5.080, 80),
            new SkewSample(60.0, 60.082, 82)
        };

        var report = FilterSyncCompare.Compare(off, on);
        Assert.Equal("PASS", report.FiltersOff.Result);
        Assert.Equal("FAIL", report.FiltersOn.Result);
        Assert.StartsWith("FAIL", report.Summary);
    }

    [Fact]
    public void Compare_NotRun_WhenEitherLegHasNoPairs()
    {
        var off = new[] { new SkewSample(5.0, 5.010, 10) };
        var report = FilterSyncCompare.Compare(off, []);
        Assert.Equal("NOT RUN", report.FiltersOn.Result);
        Assert.StartsWith("NOT RUN", report.Summary);
    }
}
