using PulseCast.App.Services;
using Xunit;

namespace PulseCast.App.Tests;

public class FfmpegExitMessageTests
{
    [Fact]
    public void Describe_MapsWsaeconnaborted_ToPlainWords()
    {
        const int code = -10053;
        var message = FfmpegExitMessage.Describe(code);

        Assert.Contains("RTMP", message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("aborted", message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("-10053", message, StringComparison.Ordinal);
        Assert.DoesNotContain(code.ToString(), message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(-10054)]
    [InlineData(-10061)]
    public void Describe_MapsRelatedWinsockDisconnects_ToPlainWords(int code)
    {
        var message = FfmpegExitMessage.Describe(code);

        Assert.Contains("RTMP", message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(code.ToString(), message, StringComparison.Ordinal);
    }

    [Fact]
    public void Describe_UnknownCode_KeepsCodeInFallback()
    {
        var message = FfmpegExitMessage.Describe(42);

        Assert.Contains("42", message, StringComparison.Ordinal);
        Assert.Contains("FFmpeg", message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(-10053)]
    [InlineData(-10054)]
    [InlineData(-10061)]
    public void IsTransientRtmpDisconnect_TrueForWinsockAbortFamily(int code)
    {
        Assert.True(FfmpegExitMessage.IsTransientRtmpDisconnect(code));
    }

    [Fact]
    public void IsTransientRtmpDisconnect_FalseForGenericFailure()
    {
        Assert.False(FfmpegExitMessage.IsTransientRtmpDisconnect(1));
        Assert.False(FfmpegExitMessage.IsTransientRtmpDisconnect(0));
    }
}
