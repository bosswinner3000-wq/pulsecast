using PulseCast.App.Models;
using PulseCast.App.Services;
using Xunit;

namespace PulseCast.App.Tests;

public class FfmpegCommandBuilderTests
{
    private static StreamConfig ValidConfig() => new()
    {
        ServerUrl = "rtmp://localhost/live",
        StreamKey = "unit-test-key",
        Encoder = "Windows",
        BitrateKbps = 2500
    };

    [Fact]
    public void BuildArgumentList_IncludesProgressAndExplicitMaps()
    {
        var args = FfmpegCommandBuilder.BuildArgumentList(ValidConfig());

        Assert.Contains("-progress", args);
        Assert.Contains("pipe:1", args);
        Assert.Contains("-nostats", args);
        Assert.Contains("-map", args);
        Assert.Contains("0:v:0", args);
        Assert.Contains("1:a:0", args);
        Assert.Contains("testsrc2=size=1280x720:rate=30", args);
        Assert.Contains("sine=frequency=1000:sample_rate=44100", args);
        Assert.Contains("h264_mf", args);
        Assert.Contains("aac", args);
        Assert.Contains("flv", args);
        Assert.DoesNotContain("-nostdin", args);
        Assert.DoesNotContain(args, a => a.Contains("cmd.exe", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void BuildArgumentList_IsTokenized_NotAShellString()
    {
        var args = FfmpegCommandBuilder.BuildArgumentList(ValidConfig());
        // Destination is a single ArgumentList token (no shell metacharacter join).
        Assert.Contains(args, a => a.StartsWith("rtmp://", StringComparison.OrdinalIgnoreCase));
        Assert.All(args, a => Assert.False(a.Contains(" && ", StringComparison.Ordinal)));
        Assert.DoesNotContain("unit-test-key", FfmpegCommandBuilder.BuildDiagnosticSummary(ValidConfig()), StringComparison.Ordinal);
    }

    [Fact]
    public void BuildArgumentList_MapsHardwareEncoderIds()
    {
        var nvenc = ValidConfig();
        nvenc.Encoder = "nvenc";
        Assert.Contains("h264_nvenc", FfmpegCommandBuilder.BuildArgumentList(nvenc));

        var qsv = ValidConfig();
        qsv.Encoder = "qsv";
        Assert.Contains("h264_qsv", FfmpegCommandBuilder.BuildArgumentList(qsv));

        var amf = ValidConfig();
        amf.Encoder = "amf";
        Assert.Contains("h264_amf", FfmpegCommandBuilder.BuildArgumentList(amf));
    }

    [Fact]
    public void ResolveEncoder_MapsRetiredLibx264ToH264Mf()
    {
        var config = new PulseCast.App.Models.StreamConfig { ResolvedFfmpegEncoder = "libx264" };
        Assert.Equal("h264_mf", FfmpegCommandBuilder.ResolveEncoder(config));
    }

    [Fact]
    public void BuildArgumentList_AutoWithoutResolvedId_UsesH264Mf()
    {
        var auto = ValidConfig();
        auto.Encoder = "Auto";
        auto.ResolvedFfmpegEncoder = null;
        Assert.Contains("h264_mf", FfmpegCommandBuilder.BuildArgumentList(auto));
        Assert.DoesNotContain("h264_nvenc", FfmpegCommandBuilder.BuildArgumentList(auto));
    }

    [Fact]
    public void BuildArgumentList_UsesResolvedFfmpegEncoderWhenSet()
    {
        var config = ValidConfig();
        config.Encoder = "Auto";
        config.ResolvedFfmpegEncoder = "h264_qsv";
        Assert.Contains("h264_qsv", FfmpegCommandBuilder.BuildArgumentList(config));
    }
}
