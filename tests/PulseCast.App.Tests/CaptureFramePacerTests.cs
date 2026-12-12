using PulseCast.App.Capture;
using Xunit;

namespace PulseCast.App.Tests;

public class CaptureFramePacerTests
{
    [Fact]
    public void FirstCall_EmitsImmediately()
    {
        var pacer = new CaptureFramePacer(30);

        Assert.Equal(TimeSpan.Zero, pacer.DelayUntilEmit(TimeSpan.Zero));
    }

    [Fact]
    public void BeforePeriod_WaitsRemainder()
    {
        var pacer = new CaptureFramePacer(30);
        Assert.Equal(TimeSpan.Zero, pacer.DelayUntilEmit(TimeSpan.Zero));

        var wait = pacer.DelayUntilEmit(TimeSpan.FromMilliseconds(10));

        Assert.InRange(wait.TotalMilliseconds, 20, 25);
    }

    [Fact]
    public void LateCaller_EmitsOnce_ThenWaitsFullPeriod()
    {
        var pacer = new CaptureFramePacer(30);
        Assert.Equal(TimeSpan.Zero, pacer.DelayUntilEmit(TimeSpan.Zero));
        Assert.Equal(TimeSpan.Zero, pacer.DelayUntilEmit(TimeSpan.FromMilliseconds(34)));

        Assert.Equal(TimeSpan.Zero, pacer.DelayUntilEmit(TimeSpan.FromMilliseconds(200)));
        var wait = pacer.DelayUntilEmit(TimeSpan.FromMilliseconds(200));

        Assert.InRange(wait.TotalMilliseconds, 30, 36);
    }

    [Fact]
    public void RejectsNonPositiveFrameRate()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new CaptureFramePacer(0));
    }
}
