using PulseCast.App.Services;
using Xunit;

namespace PulseCast.App.Tests;

public class StreamHealthMonitorTests
{
    private static FfmpegProgressSnapshot Snap(
        double? fps = null,
        string? speed = null,
        long? dropFrames = null,
        string progress = "continue")
    {
        var raw = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["progress"] = progress
        };
        if (fps is not null)
        {
            raw["fps"] = fps.Value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        }

        if (speed is not null)
        {
            raw["speed"] = speed;
        }

        if (dropFrames is not null)
        {
            raw["drop_frames"] = dropFrames.Value.ToString();
        }

        return FfmpegProgressSnapshot.FromDictionary(raw);
    }

    private static StreamHealthMonitor Monitor(int consecutiveNeeded, int warmupSamples = 0, int recoverySamples = 0)
        => new(targetFps: 30, consecutiveNeeded: consecutiveNeeded, warmupSamples: warmupSamples, recoverySamples: recoverySamples);

    [Fact]
    public void Observe_DoesNotWarn_WhenFpsNearTarget()
    {
        var monitor = Monitor(consecutiveNeeded: 3);
        Assert.Null(monitor.Observe(Snap(fps: 29.5, speed: "1.00x")).Warning);
        Assert.Null(monitor.Observe(Snap(fps: 30.1, speed: "0.99x")).Warning);
        Assert.Null(monitor.Observe(Snap(fps: 28.0, speed: "1.01x")).Warning);
        Assert.Empty(monitor.Events);
    }

    [Fact]
    public void Observe_Warns_AfterSustainedLowFps()
    {
        var monitor = Monitor(consecutiveNeeded: 3);
        Assert.Null(monitor.Observe(Snap(fps: 20, speed: "0.70x")).Warning);
        Assert.Null(monitor.Observe(Snap(fps: 18, speed: "0.65x")).Warning);
        var warning = monitor.Observe(Snap(fps: 17, speed: "0.60x"));

        Assert.True(warning.Changed);
        Assert.NotNull(warning.Warning);
        Assert.Equal(StreamHealthKind.EncoderOverload, warning.Warning!.Kind);
        Assert.Contains("overloaded", warning.Warning.PlainStatus, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Lower video quality", warning.Warning.SuggestedAction, StringComparison.OrdinalIgnoreCase);
        Assert.Single(monitor.Events);
    }

    [Fact]
    public void Observe_DropFramesZero_DoesNotHideLowFpsOrSpeedOverload()
    {
        var monitor = Monitor(consecutiveNeeded: 3);
        Assert.False(monitor.Observe(Snap(fps: 12, speed: "0.50x", dropFrames: 0)).Changed);
        Assert.False(monitor.Observe(Snap(fps: 11, speed: "0.45x", dropFrames: 0)).Changed);
        var warning = monitor.Observe(Snap(fps: 10, speed: "0.40x", dropFrames: 0));

        Assert.True(warning.Changed);
        Assert.Equal(StreamHealthKind.EncoderOverload, warning.Warning!.Kind);
        Assert.Contains("overloaded", warning.Warning.PlainStatus, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Observe_DropFramesZero_DoesNotHideSpeedOverload_WhenFpsIsFine()
    {
        var monitor = Monitor(consecutiveNeeded: 2);
        Assert.False(monitor.Observe(Snap(fps: 30, speed: "0.50x", dropFrames: 0)).Changed);
        var warning = monitor.Observe(Snap(fps: 30, speed: "0.40x", dropFrames: 0));

        Assert.True(warning.Changed);
        Assert.Equal(StreamHealthKind.EncoderOverload, warning.Warning!.Kind);
    }

    [Fact]
    public void Observe_Warns_OnRisingDropFrames()
    {
        var monitor = Monitor(consecutiveNeeded: 3);
        Assert.Null(monitor.Observe(Snap(fps: 30, speed: "1.0x", dropFrames: 0)).Warning);
        var warning = monitor.Observe(Snap(fps: 30, speed: "1.0x", dropFrames: 120));

        Assert.True(warning.Changed);
        Assert.Equal(StreamHealthKind.DroppedFrames, warning.Warning!.Kind);
        Assert.Contains("dropped", warning.Warning.PlainStatus, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Lower video quality", warning.Warning.SuggestedAction, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Observe_IgnoresStartupZeroFpsAndNaSpeed_ThenCountsThemAsOverload()
    {
        var monitor = Monitor(consecutiveNeeded: 2, warmupSamples: 3);
        for (var i = 0; i < 3; i++)
        {
            var ignored = monitor.Observe(Snap(fps: 0, speed: "N/A"));
            Assert.False(ignored.Changed);
            Assert.Null(ignored.Warning);
        }

        Assert.Empty(monitor.Events);

        Assert.False(monitor.Observe(Snap(fps: 0, speed: "N/A")).Changed);
        var warning = monitor.Observe(Snap(fps: 0, speed: "N/A"));
        Assert.True(warning.Changed);
        Assert.Equal(StreamHealthKind.EncoderOverload, warning.Warning!.Kind);
    }

    private static readonly (double Fps, string Speed)[] HealthyVeryfastRamp =
    [
        (0.00, "0.133x"),
        (19.00, "0.567x"),
        (22.66, "0.711x"),
        (24.50, "0.783x"),
        (25.59, "0.826x"),
        (26.33, "0.855x"),
        (26.85, "0.876x"),
        (27.24, "0.891x"),
        (27.55, "0.904x")
    ];

    [Fact]
    public void Observe_HealthyFfmpegStartupRamp_DoesNotWarn()
    {
        // Exact 9-sample cumulative ramp from a healthy 720p libx264 veryfast encode
        // on FFmpeg 7.1, then settled output.
        var monitor = new StreamHealthMonitor(targetFps: 30, consecutiveNeeded: 3);
        Assert.Equal(10, StreamHealthMonitor.DefaultWarmupSamples);
        Assert.Equal(StreamHealthMonitor.DefaultWarmupSamples, monitor.WarmupSamples);

        foreach (var (fps, speed) in HealthyVeryfastRamp)
        {
            var sample = monitor.Observe(Snap(fps: fps, speed: speed));
            Assert.False(sample.Changed);
            Assert.Null(sample.Warning);
        }

        foreach (var (fps, speed) in new (double Fps, string Speed)[] { (28.2, "0.92x"), (30.00, "1.00x") })
        {
            var settled = monitor.Observe(Snap(fps: fps, speed: speed));
            Assert.False(settled.Changed);
            Assert.Null(settled.Warning);
        }

        Assert.Null(monitor.ActiveWarning);
        Assert.Empty(monitor.Events);
    }

    [Fact]
    public void Observe_SustainedOverload_AfterWarmup_StillWarns()
    {
        var monitor = new StreamHealthMonitor(targetFps: 30, consecutiveNeeded: 3);
        for (var i = 0; i < monitor.WarmupSamples; i++)
        {
            Assert.Null(monitor.Observe(Snap(fps: 10, speed: "0.40x")).Warning);
        }

        Assert.Empty(monitor.Events);
        Assert.False(monitor.Observe(Snap(fps: 12, speed: "0.40x")).Changed);
        Assert.False(monitor.Observe(Snap(fps: 11, speed: "0.40x")).Changed);
        var warning = monitor.Observe(Snap(fps: 10, speed: "0.40x"));

        Assert.True(warning.Changed);
        Assert.Equal(StreamHealthKind.EncoderOverload, warning.Warning!.Kind);
        Assert.Contains("overloaded", warning.Warning.PlainStatus, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ResetTransientState_RestartsWarmup_SoReconnectRampDoesNotWarn()
    {
        var monitor = new StreamHealthMonitor(targetFps: 30, consecutiveNeeded: 3);
        for (var i = 0; i < monitor.WarmupSamples; i++)
        {
            monitor.Observe(Snap(fps: 30, speed: "1.00x"));
        }

        monitor.Observe(Snap(fps: 10, speed: "0.40x"));
        monitor.Observe(Snap(fps: 10, speed: "0.40x"));
        Assert.Equal(StreamHealthKind.EncoderOverload, monitor.Observe(Snap(fps: 10, speed: "0.40x")).Warning!.Kind);
        var overloadEvents = monitor.Events.Count(e => e.Kind == StreamHealthKind.EncoderOverload);

        monitor.ResetTransientState();

        foreach (var (fps, speed) in HealthyVeryfastRamp)
        {
            Assert.Null(monitor.Observe(Snap(fps: fps, speed: speed)).Warning);
        }

        Assert.Null(monitor.ActiveWarning);
        Assert.Equal(overloadEvents, monitor.Events.Count(e => e.Kind == StreamHealthKind.EncoderOverload));

        // Ninth ramp sample used 9 of the restarted 10. One warm-up sample remains,
        // then three low samples must warn again.
        Assert.Null(monitor.Observe(Snap(fps: 28.5, speed: "0.95x")).Warning);
        Assert.False(monitor.Observe(Snap(fps: 10, speed: "0.40x")).Changed);
        Assert.False(monitor.Observe(Snap(fps: 10, speed: "0.40x")).Changed);
        var again = monitor.Observe(Snap(fps: 10, speed: "0.40x"));
        Assert.True(again.Changed);
        Assert.Equal(StreamHealthKind.EncoderOverload, again.Warning!.Kind);
    }

    [Fact]
    public void Observe_Warmup_RecordsDropBaseline_WithoutAStartupDropWarning()
    {
        var monitor = Monitor(consecutiveNeeded: 3, warmupSamples: 2);
        Assert.Null(monitor.Observe(Snap(fps: 10, speed: "0.20x", dropFrames: 0)).Warning);
        Assert.Null(monitor.Observe(Snap(fps: 10, speed: "0.20x", dropFrames: 80)).Warning);
        Assert.DoesNotContain(monitor.Events, e => e.Kind == StreamHealthKind.DroppedFrames);

        var steady = monitor.Observe(Snap(fps: 30, speed: "1.00x", dropFrames: 80));
        Assert.Null(steady.Warning);

        var jump = monitor.Observe(Snap(fps: 30, speed: "1.00x", dropFrames: 120));
        Assert.Equal(StreamHealthKind.DroppedFrames, jump.Warning!.Kind);
    }

    [Fact]
    public void Observe_FiresOverloadOnce_AndClearsAfterHealthySamples_EvenWhenDropFramesStayZero()
    {
        var monitor = Monitor(consecutiveNeeded: 3, recoverySamples: 3);
        StreamHealthObservation raised = default;
        for (var i = 0; i < 3; i++)
        {
            raised = monitor.Observe(Snap(fps: 10, speed: "0.40x", dropFrames: 0));
        }

        Assert.True(raised.Changed);
        Assert.Equal(StreamHealthKind.EncoderOverload, raised.Warning!.Kind);

        var repeat = monitor.Observe(Snap(fps: 10, speed: "0.40x", dropFrames: 0));
        Assert.False(repeat.Changed);
        Assert.Equal(StreamHealthKind.EncoderOverload, repeat.Warning!.Kind);
        Assert.Single(monitor.Events, e => e.Kind == StreamHealthKind.EncoderOverload);

        Assert.False(monitor.Observe(Snap(fps: 30, speed: "1.00x", dropFrames: 0)).Changed);
        Assert.False(monitor.Observe(Snap(fps: 30, speed: "1.00x", dropFrames: 0)).Changed);
        var cleared = monitor.Observe(Snap(fps: 30, speed: "1.00x", dropFrames: 0));
        Assert.True(cleared.Changed);
        Assert.Null(cleared.Warning);
        Assert.Null(monitor.ActiveWarning);
    }

    [Fact]
    public void ResetTransientState_ClearsStreakAndDropBaseline_KeepsEvents()
    {
        var monitor = Monitor(consecutiveNeeded: 3);
        monitor.Observe(Snap(fps: 30, speed: "1.0x", dropFrames: 0));
        Assert.False(monitor.Observe(Snap(fps: 10, speed: "0.40x", dropFrames: 0)).Changed);
        Assert.False(monitor.Observe(Snap(fps: 10, speed: "0.40x", dropFrames: 0)).Changed);
        Assert.Null(monitor.ActiveWarning);

        monitor.ResetTransientState();

        // Streak of 2 must not carry over: the next low sample is not yet an overload.
        var after = monitor.Observe(Snap(fps: 10, speed: "0.40x", dropFrames: 40));
        Assert.False(after.Changed);
        Assert.Null(after.Warning);

        // Drop baseline was cleared, so 40 is the first sample of the new process, not a delta.
        Assert.DoesNotContain(monitor.Events, e => e.Kind == StreamHealthKind.DroppedFrames);
    }

    [Fact]
    public void ResetTransientState_KeepsPriorEvents_AndClearsActiveWarning()
    {
        var monitor = Monitor(consecutiveNeeded: 1);
        var raised = monitor.Observe(Snap(fps: 8, speed: "0.30x", dropFrames: 0));
        Assert.Equal(StreamHealthKind.EncoderOverload, raised.Warning!.Kind);
        var kept = monitor.Events.Count;

        monitor.ResetTransientState();

        Assert.Null(monitor.ActiveWarning);
        Assert.Equal(kept, monitor.Events.Count);
        Assert.Contains("overload", monitor.BuildPostStreamSummary(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ApplyStepDown_ReducesBitrate_AndRecordsEvent()
    {
        var monitor = Monitor(consecutiveNeeded: 2);
        monitor.Observe(Snap(fps: 10, speed: "0.4x"));
        monitor.Observe(Snap(fps: 10, speed: "0.4x"));

        var result = monitor.ApplyStepDown(currentBitrateKbps: 6000, minBitrateKbps: 500);
        Assert.Equal(4500, result.NewBitrateKbps);
        Assert.Contains("6000", result.Explanation, StringComparison.Ordinal);
        Assert.Contains("4500", result.Explanation, StringComparison.Ordinal);
        Assert.Contains(monitor.Events, e => e.Kind == StreamHealthKind.StepDownApplied);
    }

    [Fact]
    public void StepDownFooter_AtFloor_DoesNotClaimAStepDown()
    {
        var floor = new StepDownResult(500, 500, "Video quality is already at the minimum of 500 kbps.");
        Assert.False(floor.Decreased);
        Assert.Contains("minimum", floor.FooterText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("500", floor.FooterText, StringComparison.Ordinal);
        Assert.DoesNotContain("stepped down for the next reconnect", floor.FooterText, StringComparison.OrdinalIgnoreCase);

        var applied = new StepDownResult(6000, 4500, "Stepped down.");
        Assert.True(applied.Decreased);
        Assert.Equal(StepDownResult.AppliedFooter, applied.FooterText);
    }

    [Fact]
    public void ApplyStepDown_AtFloor_DoesNotLogNoOpStepDown()
    {
        var monitor = Monitor(consecutiveNeeded: 1);
        var result = monitor.ApplyStepDown(currentBitrateKbps: 500, minBitrateKbps: 500);

        Assert.Equal(500, result.PreviousBitrateKbps);
        Assert.Equal(500, result.NewBitrateKbps);
        Assert.DoesNotContain("from 500 kbps to 500 kbps", result.Explanation, StringComparison.Ordinal);
        Assert.Contains("minimum", result.Explanation, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(monitor.Events, e => e.Kind == StreamHealthKind.StepDownApplied);
    }

    [Fact]
    public async Task Observe_ApplyStepDown_AndSummary_CanRunConcurrently()
    {
        var monitor = Monitor(consecutiveNeeded: 2);
        var errors = 0;
        var tasks = Enumerable.Range(0, 8).Select(i => Task.Run(() =>
        {
            for (var n = 0; n < 100; n++)
            {
                try
                {
                    if ((n + i) % 11 == 0)
                    {
                        monitor.ApplyStepDown(4000, 500);
                    }
                    else if ((n + i) % 7 == 0)
                    {
                        _ = monitor.BuildPostStreamSummary();
                    }
                    else if ((n + i) % 13 == 0)
                    {
                        monitor.ResetTransientState();
                    }
                    else
                    {
                        var low = (n + i) % 2 == 0;
                        monitor.Observe(Snap(
                            fps: low ? 10 : 30,
                            speed: low ? "0.40x" : "1.00x",
                            dropFrames: n % 50));
                    }
                }
                catch
                {
                    Interlocked.Increment(ref errors);
                }
            }
        })).ToArray();

        await Task.WhenAll(tasks);
        Assert.Equal(0, errors);
        _ = monitor.BuildPostStreamSummary();
        _ = monitor.Events.Count;
    }

    [Fact]
    public void BuildPostStreamSummary_RedactsNothingSecret_AndListsEvents()
    {
        var monitor = Monitor(consecutiveNeeded: 1);
        monitor.Observe(Snap(fps: 5, speed: "0.2x"));
        monitor.ApplyStepDown(6000, 500);

        var summary = monitor.BuildPostStreamSummary();
        Assert.Contains("overload", summary, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("stepped down", summary, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("rtmp://", summary, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("streamkey", summary, StringComparison.OrdinalIgnoreCase);
    }
}
