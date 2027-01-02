using PulseCast.App.Services;
using PulseCast.App.Tests.Fakes;
using PulseCast.App.Validation;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>
/// Milestone 1.6 forced-overload simulation using synthetic FFmpeg progress
/// samples. No Dell encode soak is required.
/// </summary>
public class MockHardwareOverloadSimulationTests
{
    private static readonly (double Fps, string Speed)[] HealthyStartupRamp =
    [
        (0.00, "0.133x"),
        (19.00, "0.567x"),
        (22.66, "0.711x"),
        (24.50, "0.783x"),
        (25.59, "0.826x"),
        (26.33, "0.855x"),
        (26.85, "0.876x"),
        (27.24, "0.891x"),
        (27.55, "0.904x"),
        (28.20, "0.920x")
    ];

    [Fact]
    public void ForcedOverload_WarmupDoesNotWarn_ThenSustainedSlowSpeedRaisesOnce()
    {
        var monitor = new StreamHealthMonitor(targetFps: 30, consecutiveNeeded: 3);
        Assert.Equal(10, StreamHealthMonitor.DefaultWarmupSamples);

        foreach (var (fps, speed) in HealthyStartupRamp)
        {
            var sample = monitor.Observe(MockHardwareHarness.Snap(fps, speed));
            Assert.False(sample.Changed);
            Assert.Null(sample.Warning);
        }

        Assert.Empty(monitor.Events);

        StreamHealthObservation last = default;
        for (var i = 0; i < 3; i++)
        {
            last = monitor.Observe(MockHardwareHarness.Snap(12, "0.72x"));
            if (i < 2)
            {
                Assert.False(last.Changed);
                Assert.Null(last.Warning);
            }
        }

        Assert.True(last.Changed);
        Assert.Equal(StreamHealthKind.EncoderOverload, last.Warning!.Kind);
        Assert.Contains("overloaded", last.Warning.PlainStatus, StringComparison.OrdinalIgnoreCase);

        var repeat = monitor.Observe(MockHardwareHarness.Snap(11, "0.70x"));
        Assert.False(repeat.Changed);
        Assert.Equal(StreamHealthKind.EncoderOverload, repeat.Warning!.Kind);
        Assert.Single(monitor.Events, e => e.Kind == StreamHealthKind.EncoderOverload);
    }

    [Fact]
    public void ForcedOverload_StepDownHonorsFloor_ThenRecoveryClearsWarning()
    {
        var monitor = new StreamHealthMonitor(targetFps: 30, consecutiveNeeded: 3);
        for (var i = 0; i < monitor.WarmupSamples; i++)
        {
            Assert.Null(monitor.Observe(MockHardwareHarness.Snap(30, "1.00x")).Warning);
        }

        for (var i = 0; i < 3; i++)
        {
            monitor.Observe(MockHardwareHarness.Snap(10, "0.40x"));
        }

        Assert.Equal(StreamHealthKind.EncoderOverload, monitor.ActiveWarning!.Kind);

        var bitrate = 6000;
        var first = monitor.ApplyStepDown(bitrate, StreamConfigValidator.MinBitrateKbps);
        Assert.Equal(4500, first.NewBitrateKbps);
        Assert.True(first.Decreased);
        bitrate = first.NewBitrateKbps;

        while (bitrate > StreamConfigValidator.MinBitrateKbps)
        {
            var next = monitor.ApplyStepDown(bitrate, StreamConfigValidator.MinBitrateKbps);
            Assert.True(next.NewBitrateKbps >= StreamConfigValidator.MinBitrateKbps);
            Assert.True(next.NewBitrateKbps < bitrate || next.NewBitrateKbps == StreamConfigValidator.MinBitrateKbps);
            bitrate = next.NewBitrateKbps;
        }

        Assert.Equal(500, bitrate);
        var floor = monitor.ApplyStepDown(bitrate, StreamConfigValidator.MinBitrateKbps);
        Assert.Equal(500, floor.NewBitrateKbps);
        Assert.False(floor.Decreased);
        Assert.DoesNotContain("from 500 kbps to 500 kbps", floor.Explanation, StringComparison.Ordinal);

        // ApplyStepDown already clears the active warning. Feed healthy samples
        // and confirm the monitor stays clear (recovery path after a live warning).
        var recovered = new StreamHealthMonitor(targetFps: 30, consecutiveNeeded: 3);
        for (var i = 0; i < recovered.WarmupSamples; i++)
        {
            recovered.Observe(MockHardwareHarness.Snap(30, "1.00x"));
        }

        for (var i = 0; i < 3; i++)
        {
            recovered.Observe(MockHardwareHarness.Snap(10, "0.40x"));
        }

        Assert.NotNull(recovered.ActiveWarning);
        Assert.False(recovered.Observe(MockHardwareHarness.Snap(30, "1.00x")).Changed);
        Assert.False(recovered.Observe(MockHardwareHarness.Snap(30, "1.00x")).Changed);
        var cleared = recovered.Observe(MockHardwareHarness.Snap(30, "1.00x"));
        Assert.True(cleared.Changed);
        Assert.Null(cleared.Warning);
        Assert.Null(recovered.ActiveWarning);
    }

    [Fact]
    public void ForcedOverload_SlowSpeedBelowNineTenths_IsTheTrigger_EvenWhenFpsLooksFine()
    {
        var monitor = new StreamHealthMonitor(targetFps: 30, consecutiveNeeded: 3);
        for (var i = 0; i < monitor.WarmupSamples; i++)
        {
            monitor.Observe(MockHardwareHarness.Snap(8, "0.20x"));
        }

        Assert.Null(monitor.ActiveWarning);
        Assert.False(monitor.Observe(MockHardwareHarness.Snap(30, "0.89x")).Changed);
        Assert.False(monitor.Observe(MockHardwareHarness.Snap(30, "0.85x")).Changed);
        var warning = monitor.Observe(MockHardwareHarness.Snap(30, "0.80x"));
        Assert.True(warning.Changed);
        Assert.Equal(StreamHealthKind.EncoderOverload, warning.Warning!.Kind);
    }

    [Fact(Timeout = 20000)]
    public async Task StreamService_StepDown_UpdatesActiveBitrate_AndStopsAtFloor()
    {
        var stub = MockHardwareHarness.CreateStubFfmpeg(out var dir);
        StreamService? service = null;
        try
        {
            service = MockHardwareHarness.CreateIdleService(stub);
            var config = MockHardwareHarness.SyntheticConfig(EncoderLabels.Windows, resolved: "h264_mf");
            config.BitrateKbps = 6000;
            await service.StartAsync(config);

            var first = service.ApplyVideoQualityStepDown(6000);
            Assert.Equal(4500, first.NewBitrateKbps);

            var atFloor = service.ApplyVideoQualityStepDown(500);
            Assert.Equal(500, atFloor.NewBitrateKbps);
            Assert.False(atFloor.Decreased);

            await service.StopAsync();
        }
        finally
        {
            await MockHardwareHarness.DisposeQuietly(service, dir: dir);
        }
    }
}
