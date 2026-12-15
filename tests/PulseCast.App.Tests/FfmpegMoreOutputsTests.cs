using PulseCast.App.Models;
using PulseCast.App.Services;
using Xunit;

namespace PulseCast.App.Tests;

public class FfmpegMoreOutputsTests
{
    private static StreamConfig BaseConfig() => new()
    {
        ServerUrl = "rtmp://localhost/live",
        StreamKey = "unit-test-key",
        Encoder = "x264",
        BitrateKbps = 2500,
        Destination = OutputDestination.LocalTest
    };

    [Fact]
    public void BuildArgumentList_Srt_UsesMpegTsMux()
    {
        var config = BaseConfig();
        config.Destination = OutputDestination.CustomSrt;
        config.ServerUrl = "srt://127.0.0.1:9000";
        config.StreamKey = "live/demo";

        var args = FfmpegCommandBuilder.BuildArgumentList(config).ToList();

        Assert.Equal("-y", args[0]);
        Assert.Contains("mpegts", args);
        Assert.DoesNotContain(args, a => a.Equals("flv", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(args, a => a.StartsWith("srt://", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(args, a => a.Contains("streamid=", StringComparison.OrdinalIgnoreCase)
                                   || a.Contains("live/demo", StringComparison.Ordinal));
    }

    [Fact]
    public void BuildArgumentList_Whip_UsesWhipMuxAndBearerWhenKeyPresent()
    {
        var config = BaseConfig();
        config.Destination = OutputDestination.CustomWhip;
        config.ServerUrl = "https://example.com/whip/endpoint";
        config.StreamKey = "whip-token";

        var args = FfmpegCommandBuilder.BuildArgumentList(config).ToList();

        Assert.Contains("whip", args);
        Assert.Contains("https://example.com/whip/endpoint", args);
        Assert.Contains("-headers", args);
        var headerIndex = args.IndexOf("-headers");
        Assert.Contains("Authorization: Bearer whip-token", args[headerIndex + 1], StringComparison.Ordinal);
        Assert.DoesNotContain(args, a => a.Equals("flv", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void BuildArgumentList_RecordToThisPc_WritesMp4Only()
    {
        var config = BaseConfig();
        config.Destination = OutputDestination.RecordToThisPc;
        config.RecordLocally = true;
        config.LocalRecordingPath = @"C:\Videos\PulseCast\copy.mp4";
        config.ServerUrl = string.Empty;
        config.StreamKey = string.Empty;

        var args = FfmpegCommandBuilder.BuildArgumentList(config).ToList();

        Assert.Equal("-y", args[0]);
        Assert.Contains("mp4", args);
        Assert.Contains(@"C:\Videos\PulseCast\copy.mp4", args);
        Assert.DoesNotContain("tee", args);
        Assert.DoesNotContain(args, a => a.Equals("flv", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(args, a => a.StartsWith("rtmp", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void BuildArgumentList_SaveACopyWithRtmp_UsesTeeOnce()
    {
        var config = BaseConfig();
        config.RecordLocally = true;
        config.LocalRecordingPath = @"C:\recordings\session.mp4";

        var args = FfmpegCommandBuilder.BuildArgumentList(config).ToList();

        Assert.Equal("-y", args[0]);
        Assert.Equal(1, args.Count(a => a == "-c:v"));
        var teeIndex = args.IndexOf("tee");
        Assert.True(teeIndex > args.IndexOf("-c:v"));
        var spec = args[teeIndex + 1];
        Assert.Contains("[f=flv:onfail=abort]", spec, StringComparison.Ordinal);
        Assert.Contains("rtmp://localhost/live/unit-test-key", spec, StringComparison.Ordinal);
        Assert.Contains("[f=mp4:movflags=+faststart:onfail=abort]", spec, StringComparison.Ordinal);
        Assert.Contains("C:/recordings/session.mp4", spec, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildArgumentList_SaveACopyWithSrt_PutsMpegTsOnTeeSlave()
    {
        var config = BaseConfig();
        config.Destination = OutputDestination.CustomSrt;
        config.ServerUrl = "srt://127.0.0.1:9000";
        config.StreamKey = "pub";
        config.RecordLocally = true;
        config.LocalRecordingPath = @"C:\Videos\PulseCast\srt-copy.mp4";

        var args = FfmpegCommandBuilder.BuildArgumentList(config).ToList();
        var spec = args[args.IndexOf("tee") + 1];

        Assert.Contains("f=mpegts:onfail=abort", spec, StringComparison.Ordinal);
        Assert.Contains("srt://", spec, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("f=mp4:movflags=+faststart:onfail=abort", spec, StringComparison.Ordinal);
        Assert.Contains("C:/Videos/PulseCast/srt-copy.mp4", spec, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildArgumentList_WithoutRecording_StillSinglePublishOutput()
    {
        var args = FfmpegCommandBuilder.BuildArgumentList(BaseConfig()).ToList();
        Assert.Equal("-y", args[0]);
        Assert.DoesNotContain("tee", args);
        Assert.Equal(1, args.Count(a => a.Equals("flv", StringComparison.OrdinalIgnoreCase)));
    }
}
