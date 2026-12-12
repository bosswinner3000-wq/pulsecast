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

    [Fact]
    public void Observe_DoesNotWarn_WhenFpsNearTarget()
    {
        var monitor = new StreamHealthMonitor(targetFps: 30, consecutiveNeeded: 3);
        Assert.Null(monitor.Observe(Snap(fps: 29.5, speed: "1.00x")));
        Assert.Null(monitor.Observe(Snap(fps: 30.1, speed: "0.99x")));
        Assert.Null(monitor.Observe(Snap(fps: 28.0, speed: "1.01x")));
        Assert.Empty(monitor.Events);
    }

    [Fact]
    public void Observe_Warns_AfterSustainedLowFps()
    {
        var monitor = new StreamHealthMonitor(targetFps: 30, consecutiveNeeded: 3);
        Assert.Null(monitor.Observe(Snap(fps: 20, speed: "0.70x")));
        Assert.Null(monitor.Observe(Snap(fps: 18, speed: "0.65x")));
        var warning = monitor.Observe(Snap(fps: 17, speed: "0.60x"));

        Assert.NotNull(warning);
        Assert.Equal(StreamHealthKind.EncoderOverload, warning!.Kind);
        Assert.Contains("overloaded", warning.PlainStatus, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Lower video quality", warning.SuggestedAction, StringComparison.OrdinalIgnoreCase);
        Assert.Single(monitor.Events);
    }

    [Fact]
    public void Observe_Warns_OnRisingDropFrames()
    {
        var monitor = new StreamHealthMonitor(targetFps: 30, consecutiveNeeded: 3);
        Assert.Null(monitor.Observe(Snap(fps: 30, speed: "1.0x", dropFrames: 0)));
        var warning = monitor.Observe(Snap(fps: 30, speed: "1.0x", dropFrames: 120));

        Assert.NotNull(warning);
        Assert.Equal(StreamHealthKind.DroppedFrames, warning!.Kind);
        Assert.Contains("dropped", warning.PlainStatus, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Lower video quality", warning.SuggestedAction, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ApplyStepDown_ReducesBitrate_AndRecordsEvent()
    {
        var monitor = new StreamHealthMonitor(targetFps: 30, consecutiveNeeded: 2);
        monitor.Observe(Snap(fps: 10, speed: "0.4x"));
        monitor.Observe(Snap(fps: 10, speed: "0.4x"));

        var result = monitor.ApplyStepDown(currentBitrateKbps: 6000, minBitrateKbps: 500);
        Assert.Equal(4500, result.NewBitrateKbps);
        Assert.Contains("6000", result.Explanation, StringComparison.Ordinal);
        Assert.Contains("4500", result.Explanation, StringComparison.Ordinal);
        Assert.Contains(monitor.Events, e => e.Kind == StreamHealthKind.StepDownApplied);
    }

    [Fact]
    public void BuildPostStreamSummary_RedactsNothingSecret_AndListsEvents()
    {
        var monitor = new StreamHealthMonitor(targetFps: 30, consecutiveNeeded: 1);
        monitor.Observe(Snap(fps: 5, speed: "0.2x"));
        monitor.ApplyStepDown(6000, 500);

        var summary = monitor.BuildPostStreamSummary();
        Assert.Contains("overload", summary, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("stepped down", summary, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("rtmp://", summary, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("streamkey", summary, StringComparison.OrdinalIgnoreCase);
    }
}
