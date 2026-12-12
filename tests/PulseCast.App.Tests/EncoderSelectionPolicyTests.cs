using PulseCast.App.Services;
using Xunit;

namespace PulseCast.App.Tests;

public class EncoderSelectionPolicyTests
{
    private static FfmpegProbeResult ProbeWith(params string[] encoderIds) =>
        new(@"C:\tools\ffmpeg.exe", "ffmpeg version test", encoderIds, Failure: null);

    [Fact]
    public void Auto_PrefersNvencWhenPresent()
    {
        var probe = ProbeWith("libx264", "h264_nvenc", "h264_qsv");
        var result = EncoderSelectionPolicy.Select("Auto", probe);

        Assert.Equal("NVENC", result.SelectedLabel);
        Assert.Equal("h264_nvenc", result.FfmpegId);
        Assert.False(result.FellBack);
        Assert.Contains("NVENC", result.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public void Auto_FallsBackToX264WhenNoHardware()
    {
        var probe = ProbeWith("libx264", "aac");
        var result = EncoderSelectionPolicy.Select("Auto", probe);

        Assert.Equal("x264", result.SelectedLabel);
        Assert.Equal("libx264", result.FfmpegId);
        Assert.True(result.FellBack);
    }

    [Fact]
    public void BlankOrUnknown_SelectsX264_NotAuto()
    {
        var probe = ProbeWith("libx264", "h264_nvenc");
        var blank = EncoderSelectionPolicy.Select("  ", probe);
        Assert.Equal("x264", blank.SelectedLabel);
        Assert.Equal("libx264", blank.FfmpegId);

        var unknown = EncoderSelectionPolicy.Select("mystery-encoder", probe);
        Assert.Equal("x264", unknown.SelectedLabel);
        Assert.Equal(EncoderLabels.X264, EncoderLabels.NormalizeSaved(null));
        Assert.Equal(EncoderLabels.X264, EncoderLabels.NormalizeSaved("nope"));
        Assert.Equal(EncoderLabels.Auto, EncoderLabels.NormalizeSaved("Auto"));
    }

    [Fact]
    public void ManualNvenc_FallsBackWhenUnavailable()
    {
        var probe = ProbeWith("libx264");
        var result = EncoderSelectionPolicy.Select("NVENC", probe, allowFallback: true);

        Assert.Equal("x264", result.SelectedLabel);
        Assert.True(result.FellBack);
        Assert.Contains("unavailable", result.Explanation, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ManualNvenc_FailsWhenLibx264AlsoMissing()
    {
        var probe = ProbeWith("aac");
        var result = EncoderSelectionPolicy.Select("NVENC", probe, allowFallback: true);

        Assert.True(string.IsNullOrEmpty(result.FfmpegId));
        Assert.Contains("libx264 also unavailable", result.Explanation, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ManualNvenc_FailsClosedWithoutFallback()
    {
        var probe = ProbeWith("libx264");
        var result = EncoderSelectionPolicy.Select("NVENC", probe, allowFallback: false);

        Assert.True(string.IsNullOrEmpty(result.FfmpegId));
        Assert.Contains("unavailable", result.Explanation, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AdvertisedLabels_OmitsUnsupportedHardware()
    {
        var probe = ProbeWith("libx264", "h264_qsv");
        var labels = EncoderSelectionPolicy.AdvertisedLabels(probe);

        Assert.Contains("Auto", labels);
        Assert.Contains("QSV", labels);
        Assert.Contains("x264", labels);
        Assert.DoesNotContain("NVENC", labels);
        Assert.DoesNotContain("AMF", labels);
    }

    [Fact]
    public void BuildCapabilities_MarksAvailabilityFromProbe()
    {
        var probe = ProbeWith("h264_amf", "libx264");
        var caps = EncoderSelectionPolicy.BuildCapabilities(probe);

        Assert.False(caps.Single(c => c.Label == "NVENC").Available);
        Assert.False(caps.Single(c => c.Label == "QSV").Available);
        Assert.True(caps.Single(c => c.Label == "AMF").Available);
        Assert.True(caps.Single(c => c.Label == "x264").Available);
    }
}
