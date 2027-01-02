using PulseCast.App.Models;
using PulseCast.App.Services;
using PulseCast.App.Tests.Fakes;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>
/// Milestone 1.5 mock hardware matrix: Auto encoder probe / selection / fallback
/// across NVENC, QSV, AMF, and Windows without a Dell GPU.
/// </summary>
public class MockHardwareEncoderMatrixTests
{
    [Theory]
    [InlineData("h264_nvenc", "NVENC", "h264_nvenc")]
    [InlineData("h264_qsv", "QSV", "h264_qsv")]
    [InlineData("h264_amf", "AMF", "h264_amf")]
    public async Task Probe_Auto_SelectsListedHardwareEncoder(string hardwareId, string label, string expectedId)
    {
        var runner = new FakeFfmpegProbeRunner(["h264_mf", hardwareId]);
        var probe = new FfmpegProbe(runner);
        var result = await probe.ProbeAsync("ffmpeg-mock", verifyHardwareRuntime: true);

        Assert.Null(result.Failure);
        Assert.Contains(hardwareId, result.EncoderIds);
        var selection = EncoderSelectionPolicy.Select(EncoderLabels.Auto, result);
        Assert.Equal(label, selection.SelectedLabel);
        Assert.Equal(expectedId, selection.FfmpegId);
        Assert.False(selection.FellBack);
        Assert.Contains(runner.Calls, args => args.Any(a => a.Contains("s=640x360", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Probe_Auto_FallsThroughNvencThenQsvThenAmf_WhenRuntimeFails()
    {
        var runner = new FakeFfmpegProbeRunner(
            ["h264_mf", "h264_nvenc", "h264_qsv", "h264_amf"],
            runtimeOkHardware: ["h264_amf"]);
        var probe = new FfmpegProbe(runner);
        var result = await probe.ProbeAsync("ffmpeg-mock", verifyHardwareRuntime: true);

        Assert.DoesNotContain("h264_nvenc", result.EncoderIds);
        Assert.DoesNotContain("h264_qsv", result.EncoderIds);
        Assert.Contains("h264_amf", result.EncoderIds);

        var selection = EncoderSelectionPolicy.Select(EncoderLabels.Auto, result);
        Assert.Equal(EncoderLabels.Amf, selection.SelectedLabel);
        Assert.Equal("h264_amf", selection.FfmpegId);
        Assert.False(selection.FellBack);
    }

    [Fact]
    public async Task Probe_Auto_FallsBackToWindows_WhenAllHardwareRuntimeProbesFail()
    {
        var runner = new FakeFfmpegProbeRunner(
            ["h264_mf", "h264_nvenc", "h264_qsv", "h264_amf"],
            runtimeOkHardware: []);
        var probe = new FfmpegProbe(runner);
        var result = await probe.ProbeAsync("ffmpeg-mock", verifyHardwareRuntime: true);

        Assert.Contains("h264_mf", result.EncoderIds);
        Assert.DoesNotContain("h264_nvenc", result.EncoderIds);
        Assert.DoesNotContain("h264_qsv", result.EncoderIds);
        Assert.DoesNotContain("h264_amf", result.EncoderIds);

        var selection = EncoderSelectionPolicy.Select(EncoderLabels.Auto, result);
        Assert.Equal(EncoderLabels.Windows, selection.SelectedLabel);
        Assert.Equal("h264_mf", selection.FfmpegId);
        Assert.True(selection.FellBack);
    }

    [Fact]
    public async Task Probe_VersionTimeout_IsReportedAsFailure()
    {
        var runner = new FakeFfmpegProbeRunner(["h264_mf", "h264_nvenc"], versionTimeout: true);
        var probe = new FfmpegProbe(runner);
        var result = await probe.ProbeAsync("ffmpeg-mock", verifyHardwareRuntime: true);

        Assert.Equal("FFmpeg version probe timed out.", result.Failure);
        Assert.Empty(result.EncoderIds);
    }

    [Theory]
    [InlineData("h264_nvenc", "NVENC")]
    [InlineData("h264_qsv", "QSV")]
    [InlineData("h264_amf", "AMF")]
    [InlineData(null, "Windows")]
    public async Task StartAsync_AutoProbe_LaunchesSelectedEncoder(string? hardwareId, string expectedLabel)
    {
        var listed = hardwareId is null
            ? new[] { "h264_mf" }
            : new[] { "h264_mf", hardwareId };
        var expectedId = hardwareId ?? "h264_mf";
        var stub = MockHardwareHarness.CreateStubFfmpeg(out var dir);
        var captured = new List<string[]>();
        StreamService? service = null;
        try
        {
            service = MockHardwareHarness.CreateIdleService(stub, captured);
            service.EncoderProbe = new FfmpegProbe(new FakeFfmpegProbeRunner(listed));

            await service.StartAsync(MockHardwareHarness.SyntheticConfig(EncoderLabels.Auto));
            Assert.Equal(StreamStatus.Running, service.Status);
            Assert.NotNull(service.LastEncoderSelection);
            Assert.Equal(expectedLabel, service.LastEncoderSelection!.SelectedLabel);
            Assert.Equal(expectedId, service.LastEncoderSelection.FfmpegId);
            Assert.Contains(expectedId, captured.Single());

            await service.StopAsync();
            Assert.Equal(StreamStatus.Stopped, service.Status);
        }
        finally
        {
            await MockHardwareHarness.DisposeQuietly(service, dir: dir);
        }
    }

    [Fact]
    public async Task StartAsync_SimulatedNvencRuntimeFailure_AutoSelectsQsv()
    {
        var stub = MockHardwareHarness.CreateStubFfmpeg(out var dir);
        var captured = new List<string[]>();
        StreamService? service = null;
        try
        {
            service = MockHardwareHarness.CreateIdleService(stub, captured);
            service.EncoderProbe = new FfmpegProbe(new FakeFfmpegProbeRunner(
                ["h264_mf", "h264_nvenc", "h264_qsv"],
                runtimeOkHardware: ["h264_qsv"]));

            await service.StartAsync(MockHardwareHarness.SyntheticConfig(EncoderLabels.Auto));
            Assert.Equal(StreamStatus.Running, service.Status);
            Assert.Equal("h264_qsv", service.LastEncoderSelection!.FfmpegId);
            Assert.Contains("h264_qsv", captured.Single());
            Assert.DoesNotContain("h264_nvenc", captured.Single());

            await service.StopAsync();
        }
        finally
        {
            await MockHardwareHarness.DisposeQuietly(service, dir: dir);
        }
    }

    [Fact]
    public async Task StartAsync_ProbeFailure_FailsClosedWithoutLaunching()
    {
        var stub = MockHardwareHarness.CreateStubFfmpeg(out var dir);
        var launched = 0;
        StreamService? service = null;
        try
        {
            service = new StreamService(_ =>
            {
                Interlocked.Increment(ref launched);
                return MockHardwareHarness.CreateIdleProcess();
            })
            {
                FfmpegPath = stub,
                EncoderProbe = new FfmpegProbe(new FakeFfmpegProbeRunner(["h264_mf"], versionTimeout: true)),
                GracefulQuitDeadline = TimeSpan.FromMilliseconds(200),
                ForcedExitDeadline = TimeSpan.FromSeconds(2),
                DrainDeadline = TimeSpan.FromMilliseconds(200)
            };

            await service.StartAsync(MockHardwareHarness.SyntheticConfig(EncoderLabels.Auto));
            Assert.Equal(StreamStatus.Failed, service.Status);
            Assert.Contains("probe failed", service.LastFailure ?? string.Empty, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(0, launched);
        }
        finally
        {
            await MockHardwareHarness.DisposeQuietly(service, dir: dir);
        }
    }

    [Fact(Timeout = 20000)]
    public async Task StartAsync_HardwareLaunchFailure_FallsBackToWindows()
    {
        var stub = MockHardwareHarness.CreateStubFfmpeg(out var dir);
        var calls = 0;
        string[]? secondArgs = null;
        StreamService? service = null;
        try
        {
            service = new StreamService(info =>
            {
                var n = Interlocked.Increment(ref calls);
                if (n == 1)
                {
                    throw new InvalidOperationException("simulated NVENC init failure");
                }

                secondArgs = info.ArgumentList.ToArray();
                return MockHardwareHarness.CreateIdleProcess();
            })
            {
                FfmpegPath = stub,
                AllowEncoderFallback = true,
                EncoderProbe = new FfmpegProbe(new FakeFfmpegProbeRunner(["h264_mf", "h264_nvenc"])),
                GracefulQuitDeadline = TimeSpan.FromMilliseconds(200),
                ForcedExitDeadline = TimeSpan.FromSeconds(2),
                DrainDeadline = TimeSpan.FromMilliseconds(200)
            };

            await service.StartAsync(MockHardwareHarness.SyntheticConfig(EncoderLabels.Auto));
            Assert.Equal(StreamStatus.Running, service.Status);
            Assert.Equal(2, calls);
            Assert.True(service.LastEncoderSelection!.FellBack);
            Assert.Equal("h264_mf", service.LastEncoderSelection.FfmpegId);
            Assert.Contains("h264_mf", secondArgs ?? Array.Empty<string>());
            Assert.DoesNotContain("h264_nvenc", secondArgs ?? Array.Empty<string>());

            await service.StopAsync();
        }
        finally
        {
            await MockHardwareHarness.DisposeQuietly(service, dir: dir);
        }
    }
}
