using Xunit;
using PulseCast.App.Services;

namespace PulseCast.App.Tests;

public class FfmpegProbeTests
{
    private sealed class FakeRunner : IProcessOutputRunner
    {
        private readonly Queue<ProcessOutputResult> _results = new();

        public IReadOnlyList<string>? LastArguments { get; private set; }

        public void Enqueue(ProcessOutputResult result) => _results.Enqueue(result);

        public Task<ProcessOutputResult> RunAsync(
            string fileName,
            IReadOnlyList<string> arguments,
            TimeSpan timeout,
            CancellationToken cancellationToken = default)
        {
            LastArguments = arguments.ToArray();
            if (_results.Count == 0)
            {
                throw new InvalidOperationException("No fake process results queued.");
            }

            return Task.FromResult(_results.Dequeue());
        }
    }

    [Fact]
    public void ParseEncoderIds_ExtractsKnownEncoders()
    {
        const string sample = """
            Encoders:
             V..... = Video
             A..... = Audio
             V..... h264_mf              H264 via MediaFoundation
             V..... h264_nvenc           NVIDIA NVENC H.264 encoder
             A..... aac                  AAC (Advanced Audio Coding)
            """;

        var ids = FfmpegProbe.ParseEncoderIds(sample);
        Assert.Contains("h264_mf", ids);
        Assert.Contains("h264_nvenc", ids);
        Assert.Contains("aac", ids);
    }

    [Fact]
    public async Task ProbeAsync_ReturnsVersionAndEncoders()
    {
        var runner = new FakeRunner();
        runner.Enqueue(new ProcessOutputResult(
            0,
            "ffmpeg version 6.1.1 Copyright (c) 2000-2023\nconfiguration: --enable-gpl\n",
            string.Empty,
            TimedOut: false));
        runner.Enqueue(new ProcessOutputResult(
            0,
            " V..... h264_mf              H264 via MediaFoundation\n V..... h264_qsv             Intel Quick Sync\n",
            string.Empty,
            TimedOut: false));

        var probe = new FfmpegProbe(runner);
        var result = await probe.ProbeAsync(@"C:\tools\ffmpeg.exe");

        Assert.Null(result.Failure);
        Assert.Equal("ffmpeg version 6.1.1 Copyright (c) 2000-2023", result.VersionLine);
        Assert.Contains("h264_mf", result.EncoderIds);
        Assert.Contains("h264_qsv", result.EncoderIds);
        Assert.True(FfmpegProbe.SupportsVideoEncoder(result, "h264_mf"));
    }

    [Fact]
    public async Task ProbeAsync_ReportsTimeout()
    {
        var runner = new FakeRunner();
        runner.Enqueue(new ProcessOutputResult(-1, string.Empty, string.Empty, TimedOut: true));

        var probe = new FfmpegProbe(runner);
        var result = await probe.ProbeAsync("ffmpeg");

        Assert.Equal("FFmpeg version probe timed out.", result.Failure);
        Assert.Empty(result.EncoderIds);
    }

    [Fact]
    public async Task ProbeAsync_VerifyHardwareRuntime_DropsFailedHwEncoders()
    {
        var runner = new FakeRunner();
        runner.Enqueue(new ProcessOutputResult(
            0,
            "ffmpeg version 6.1.1 Copyright (c) 2000-2023\n",
            string.Empty,
            TimedOut: false));
        runner.Enqueue(new ProcessOutputResult(
            0,
            " V..... h264_mf              H264 via MediaFoundation\n V..... h264_nvenc           NVIDIA\n V..... h264_qsv             QSV\n",
            string.Empty,
            TimedOut: false));
        // Runtime encode for nvenc fails, qsv succeeds.
        runner.Enqueue(new ProcessOutputResult(1, string.Empty, "NVENC missing", TimedOut: false));
        runner.Enqueue(new ProcessOutputResult(0, string.Empty, string.Empty, TimedOut: false));
        // h264_mf is verified last.
        runner.Enqueue(new ProcessOutputResult(0, string.Empty, string.Empty, TimedOut: false));

        var probe = new FfmpegProbe(runner);
        var result = await probe.ProbeAsync(@"C:\tools\ffmpeg.exe", verifyHardwareRuntime: true);

        Assert.Null(result.Failure);
        Assert.Contains("h264_mf", result.EncoderIds);
        Assert.DoesNotContain("h264_nvenc", result.EncoderIds);
        Assert.Contains("h264_qsv", result.EncoderIds);
        Assert.True(FfmpegProbe.IsHardwareEncoderId("h264_nvenc"));
        Assert.False(FfmpegProbe.IsHardwareEncoderId("h264_mf"));
    }

    [Fact]
    public void ParseEncoderIds_ReadsRealFlagColumns()
    {
        var ids = FfmpegProbe.ParseEncoderIds(
            " V....D h264_mf              H264 via MediaFoundation (codec h264)\n" +
            " VFS..D h264_nvenc           NVIDIA\n A....D aac                  AAC\n");
        Assert.Equal(["h264_mf", "h264_nvenc", "aac"], ids);
    }

    [Theory]
    [InlineData("Auto")]
    [InlineData("Windows")]
    [InlineData("NVENC")]
    public async Task ProbeAsync_FailedMediaFoundationEncode_ExplainsMediaFeaturePack(string requested)
    {
        var runner = new FakeRunner();
        runner.Enqueue(new ProcessOutputResult(0, "ffmpeg version 8.0\n", string.Empty, TimedOut: false));
        runner.Enqueue(new ProcessOutputResult(0, " V....D h264_mf   H264 via MediaFoundation\n", string.Empty, TimedOut: false));
        runner.Enqueue(new ProcessOutputResult(1, string.Empty, "could not find any MFT", TimedOut: false));

        var result = await new FfmpegProbe(runner).ProbeAsync("ffmpeg", verifyHardwareRuntime: true);
        var selection = EncoderSelectionPolicy.Select(requested, result);

        Assert.True(result.FallbackRuntimeFailed);
        Assert.DoesNotContain("h264_mf", result.EncoderIds);
        Assert.Empty(selection.FfmpegId);
        Assert.Contains("Media Feature Pack", selection.Explanation);
    }

    [Fact]
    public async Task TryRuntimeEncodeAsync_ReportsSuccessAndFailure()
    {
        var runner = new FakeRunner();
        runner.Enqueue(new ProcessOutputResult(0, string.Empty, string.Empty, TimedOut: false));
        runner.Enqueue(new ProcessOutputResult(1, string.Empty, "fail", TimedOut: false));

        var probe = new FfmpegProbe(runner);
        Assert.True(await probe.TryRuntimeEncodeAsync("ffmpeg", "h264_mf"));
        Assert.False(await probe.TryRuntimeEncodeAsync("ffmpeg", "h264_nvenc"));
    }

    [Fact]
    public async Task TryRuntimeEncodeAsync_Uses640x360ProbeFrame()
    {
        var runner = new FakeRunner();
        runner.Enqueue(new ProcessOutputResult(0, string.Empty, string.Empty, TimedOut: false));

        var probe = new FfmpegProbe(runner);
        Assert.True(await probe.TryRuntimeEncodeAsync("ffmpeg", "h264_nvenc"));

        var joined = string.Join(" ", runner.LastArguments ?? Array.Empty<string>());
        Assert.Contains("s=640x360", joined, StringComparison.Ordinal);
        Assert.DoesNotContain("64x64", joined, StringComparison.Ordinal);
    }
}
