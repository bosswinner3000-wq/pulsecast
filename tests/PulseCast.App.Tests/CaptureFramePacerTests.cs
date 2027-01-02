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

    [Theory]
    [InlineData(34)]
    [InlineData(42)]
    [InlineData(80)]
    public void SustainedSlowWrites_KeepMostFramesNew(int writeMs)
    {
        var (fresh, repeated) = Simulate(composeMs: 2, writeMs);
        Assert.True(fresh > repeated * 4, $"fresh={fresh} repeated={repeated}");
    }

    [Fact]
    public void FastBurst_ExtendsOverSlotsMissedWhileWriting()
    {
        var pacer = new CaptureFramePacer(30);
        pacer.DelayUntilEmit(TimeSpan.Zero);
        var start = TimeSpan.FromMilliseconds(200);
        var now = start;
        pacer.DelayUntilEmit(now);
        var written = 0;
        while (pacer.ContinueCatchUp(written, now - start, now))
        {
            now += TimeSpan.FromMilliseconds(20);
            written++;
        }

        // The new frame's slot index is written + 1.
        var slotMs = (written + 1) * 1000.0 / 30;
        Assert.InRange(now.TotalMilliseconds - slotMs, -0.01, 33.4);
        Assert.True(pacer.DelayUntilEmit(now) > TimeSpan.Zero);
    }

    [Theory]
    [InlineData(false, 2, 5)]
    [InlineData(true, 7, 0)]
    public void SlowWrites_EndCatchUp_UnlessTestIgnoresThem(bool ignore, int expectedWritten, int expectedSkipped)
    {
        var pacer = new CaptureFramePacer(10) { IgnoreSlowWrites = ignore };
        pacer.DelayUntilEmit(TimeSpan.Zero);
        var now = TimeSpan.FromMilliseconds(800);
        pacer.DelayUntilEmit(now);

        var written = 0;
        while (pacer.ContinueCatchUp(written, TimeSpan.FromMilliseconds(200), now))
        {
            written++;
        }

        Assert.Equal(expectedWritten, written);
        Assert.Equal(expectedSkipped, pacer.SkippedFrames);
    }

    [Fact]
    public void SlowCompose_WithFastWrites_KeepsWallClock()
    {
        var (fresh, repeated) = Simulate(composeMs: 80, writeMs: 2);
        Assert.True(repeated > fresh);
        Assert.InRange(fresh + repeated, 890, 905);
    }

    private static (int Fresh, int Repeated) Simulate(int composeMs, int writeMs)
    {
        var pacer = new CaptureFramePacer(30);
        var write = TimeSpan.FromMilliseconds(writeMs);
        var now = TimeSpan.Zero;
        int fresh = 0, repeated = 0;
        while (now < TimeSpan.FromSeconds(30))
        {
            var wait = pacer.DelayUntilEmit(now);
            if (wait > TimeSpan.Zero)
            {
                now += wait;
                continue;
            }

            var start = now;
            for (var i = 0; pacer.ContinueCatchUp(i, now - start, now); i++)
            {
                now += write;
                repeated++;
            }

            now += TimeSpan.FromMilliseconds(composeMs) + write;
            pacer.RecordFreshWrite(write);
            fresh++;
        }

        return (fresh, repeated);
    }

    [Fact]
    public void RejectsNonPositiveFrameRate()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new CaptureFramePacer(0));
    }
}
