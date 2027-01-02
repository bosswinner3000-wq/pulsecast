using PulseCast.App.Capture;
using PulseCast.App.Models;
using PulseCast.App.Services;
using Xunit;

namespace PulseCast.App.Tests;

public class FfmpegCaptureCommandBuilderTests
{
    [Fact]
    public void BuildArgumentList_WindowsCapture_UsesRawvideoAndS16lePipes()
    {
        var config = new StreamConfig
        {
            ServerUrl = "rtmp://localhost/live",
            StreamKey = "unit-test-key",
            Encoder = "Windows",
            BitrateKbps = 2500,
            InputKind = CaptureInputKind.WindowsCapture,
            CaptureWidth = 1280,
            CaptureHeight = 720,
            CaptureVideoPipePath = @"\\.\pipe\pulsecast-v-test",
            CaptureAudioPipePath = @"\\.\pipe\pulsecast-a-test",
            CaptureFrameRate = 30
        };

        var args = FfmpegCommandBuilder.BuildArgumentList(config);
        Assert.Contains("rawvideo", args);
        Assert.Contains("bgra", args);
        Assert.Contains("1280x720", args);
        Assert.Contains(@"\\.\pipe\pulsecast-v-test", args);
        Assert.Contains("s16le", args);
        Assert.Contains(@"\\.\pipe\pulsecast-a-test", args);
        // Wallclock PTS caused DTS>PTS on FLV readers; use demuxer PTS from -framerate / -ar.
        Assert.DoesNotContain("-use_wallclock_as_timestamps", args);
        Assert.Contains("-fflags", args);
        Assert.Contains("+genpts", args);
        Assert.Contains("scale=trunc(iw/2)*2:trunc(ih/2)*2", args);
        Assert.Contains("aresample=async=1:first_pts=0", args);
        Assert.DoesNotContain(args, a => a.Contains("testsrc2", StringComparison.Ordinal));
        Assert.DoesNotContain("-shortest", args);
        Assert.Contains("48000", args);

        config.CaptureHeight = 30;
        Assert.Contains(@"scale=trunc(iw/2)*2:trunc(ih/2)*2,pad=max(iw\,64):max(ih\,64)", FfmpegCommandBuilder.BuildArgumentList(config));
        config.Encoder = "NVENC";
        var hardware = FfmpegCommandBuilder.BuildArgumentList(config);
        Assert.Contains("scale=trunc(iw/2)*2:trunc(ih/2)*2", hardware);
        Assert.DoesNotContain("-profile:v", hardware);
    }

    [Fact]
    public void BuildArgumentList_WindowsCapture_RequiresPipePaths()
    {
        var config = new StreamConfig
        {
            ServerUrl = "rtmp://localhost/live",
            StreamKey = "k",
            InputKind = CaptureInputKind.WindowsCapture,
            CaptureWidth = 640,
            CaptureHeight = 360
        };

        Assert.Throws<InvalidOperationException>(() => FfmpegCommandBuilder.BuildArgumentList(config));
    }

    [Fact]
    public void BuildArgumentList_Synthetic_UnchangedLavfiDefaults()
    {
        var config = new StreamConfig
        {
            ServerUrl = "rtmp://localhost/live",
            StreamKey = "unit-test-key",
            Encoder = "Windows",
            BitrateKbps = 2500,
            InputKind = CaptureInputKind.Synthetic
        };

        var args = FfmpegCommandBuilder.BuildArgumentList(config);
        Assert.Contains("testsrc2=size=1280x720:rate=30", args);
        Assert.Contains("sine=frequency=1000:sample_rate=44100", args);
    }
}
