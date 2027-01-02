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
        var probe = ProbeWith("h264_mf", "h264_nvenc", "h264_qsv");
        var result = EncoderSelectionPolicy.Select("Auto", probe);

        Assert.Equal("NVENC", result.SelectedLabel);
        Assert.Equal("h264_nvenc", result.FfmpegId);
        Assert.False(result.FellBack);
        Assert.Contains("NVENC", result.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public void Auto_FallsBackToWindowsWhenNoHardware()
    {
        var probe = ProbeWith("h264_mf", "aac");
        var result = EncoderSelectionPolicy.Select("Auto", probe);

        Assert.Equal("Windows", result.SelectedLabel);
        Assert.Equal("h264_mf", result.FfmpegId);
        Assert.True(result.FellBack);
    }

    [Fact]
    public void BlankOrUnknown_SelectsWindows_NotAuto()
    {
        var probe = ProbeWith("h264_mf", "h264_nvenc");
        var blank = EncoderSelectionPolicy.Select("  ", probe);
        Assert.Equal("Windows", blank.SelectedLabel);
        Assert.Equal("h264_mf", blank.FfmpegId);

        var unknown = EncoderSelectionPolicy.Select("mystery-encoder", probe);
        Assert.Equal("Windows", unknown.SelectedLabel);
        Assert.Equal(EncoderLabels.Windows, EncoderLabels.NormalizeSaved(null));
        Assert.Equal(EncoderLabels.Windows, EncoderLabels.NormalizeSaved("nope"));
        Assert.Equal(EncoderLabels.Windows, EncoderLabels.NormalizeSaved("x264"));
        Assert.Equal(EncoderLabels.Auto, EncoderLabels.NormalizeSaved("Auto"));
    }

    [Fact]
    public void ManualNvenc_FallsBackWhenUnavailable()
    {
        var probe = ProbeWith("h264_mf");
        var result = EncoderSelectionPolicy.Select("NVENC", probe, allowFallback: true);

        Assert.Equal("Windows", result.SelectedLabel);
        Assert.True(result.FellBack);
        Assert.Contains("unavailable", result.Explanation, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ManualNvenc_FailsWhenH264MfAlsoMissing()
    {
        var probe = ProbeWith("aac");
        var result = EncoderSelectionPolicy.Select("NVENC", probe, allowFallback: true);

        Assert.True(string.IsNullOrEmpty(result.FfmpegId));
        Assert.Contains("h264_mf also unavailable", result.Explanation, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ManualNvenc_FailsClosedWithoutFallback()
    {
        var probe = ProbeWith("h264_mf");
        var result = EncoderSelectionPolicy.Select("NVENC", probe, allowFallback: false);

        Assert.True(string.IsNullOrEmpty(result.FfmpegId));
        Assert.Contains("unavailable", result.Explanation, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AdvertisedLabels_OmitsUnsupportedHardware()
    {
        var probe = ProbeWith("h264_mf", "h264_qsv");
        var labels = EncoderSelectionPolicy.AdvertisedLabels(probe);

        Assert.Contains("Auto", labels);
        Assert.Contains("QSV", labels);
        Assert.Contains("Windows", labels);
        Assert.DoesNotContain("NVENC", labels);
        Assert.DoesNotContain("AMF", labels);
    }

    [Fact]
    public void BuildCapabilities_MarksAvailabilityFromProbe()
    {
        var probe = ProbeWith("h264_amf", "h264_mf");
        var caps = EncoderSelectionPolicy.BuildCapabilities(probe);

        Assert.False(caps.Single(c => c.Label == "NVENC").Available);
        Assert.False(caps.Single(c => c.Label == "QSV").Available);
        Assert.True(caps.Single(c => c.Label == "AMF").Available);
        Assert.True(caps.Single(c => c.Label == "Windows").Available);
    }
}
