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
    public void LateCaller_FillsMissedSlots_AndStaysOnGrid()
    {
        var pacer = new CaptureFramePacer(10);
        Assert.Equal(TimeSpan.Zero, pacer.DelayUntilEmit(TimeSpan.Zero));
        Assert.Equal(TimeSpan.Zero, pacer.DelayUntilEmit(TimeSpan.FromMilliseconds(110)));
        Assert.Equal(0, pacer.CatchUpFrames);

        Assert.Equal(TimeSpan.Zero, pacer.DelayUntilEmit(TimeSpan.FromMilliseconds(520)));
        Assert.Equal(3, pacer.CatchUpFrames); // 200, 300, 400
        Assert.Equal(0, pacer.SkippedFrames);
        Assert.Equal(TimeSpan.FromMilliseconds(80), pacer.DelayUntilEmit(TimeSpan.FromMilliseconds(520)));
    }

    [Fact]
    public void SlowCaller_KeepsTimelineOnWallClock()
    {
        var pacer = new CaptureFramePacer(30);
        long emitted = 0;
        for (var ms = 0; ms <= 30_000; ms += 45)
        {
            if (pacer.DelayUntilEmit(TimeSpan.FromMilliseconds(ms)) == TimeSpan.Zero)
            {
                emitted += 1 + pacer.CatchUpFrames;
                Assert.Equal(0, pacer.SkippedFrames);
            }
        }

        Assert.InRange(emitted, 898, 901);
    }

    [Fact]
    public void LongStall_CapsCatchUp_AndSkipsTheRest()
    {
        var pacer = new CaptureFramePacer(10);
        pacer.DelayUntilEmit(TimeSpan.Zero);

        Assert.Equal(TimeSpan.Zero, pacer.DelayUntilEmit(TimeSpan.FromSeconds(5)));
        Assert.Equal(10, pacer.CatchUpFrames);
        Assert.Equal(39, pacer.SkippedFrames);
        Assert.Equal(TimeSpan.FromMilliseconds(100), pacer.DelayUntilEmit(TimeSpan.FromSeconds(5)));

        pacer.Reset();
        Assert.Equal(TimeSpan.Zero, pacer.DelayUntilEmit(TimeSpan.FromSeconds(60)));
        Assert.Equal(0, pacer.CatchUpFrames);
    }

    [Fact]
    public void ExtendCatchUp_CoversSlotsMissedDuringCatchUp_WithinCap()
    {
        var pacer = new CaptureFramePacer(10);
        pacer.DelayUntilEmit(TimeSpan.Zero);
        pacer.DelayUntilEmit(TimeSpan.FromMilliseconds(400)); // Three missed, slot 400 claimed.
        Assert.Equal(0, pacer.ExtendCatchUp(TimeSpan.FromMilliseconds(450)));
        Assert.Equal(2, pacer.ExtendCatchUp(TimeSpan.FromMilliseconds(610)));
        Assert.Equal(5, pacer.ExtendCatchUp(TimeSpan.FromSeconds(9)));
        Assert.Equal(0, pacer.ExtendCatchUp(TimeSpan.FromSeconds(9)));
    }

    [Fact]
    public void RejectsNonPositiveFrameRate()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new CaptureFramePacer(0));
    }
}
