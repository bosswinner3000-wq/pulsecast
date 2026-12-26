using PulseCast.App.Services;
using Xunit;

namespace PulseCast.App.Tests;

public class OutputDestinationTests
{
    [Fact]
    public void All_ListsPlatformsBeforeProtocolCustoms_AndIncludesRecordToThisPc()
    {
        Assert.Equal(
        [
            OutputDestination.Twitch,
            OutputDestination.YouTube,
            OutputDestination.RecordToThisPc,
            OutputDestination.LocalTest,
            OutputDestination.CustomRtmp,
            OutputDestination.CustomSrt,
            OutputDestination.CustomWhip
        ],
        OutputDestination.All);

        Assert.Equal("Twitch", OutputDestination.All[0]);
        Assert.Contains(OutputDestination.RecordToThisPc, OutputDestination.All);
        Assert.True(
            Array.IndexOf(OutputDestination.All, OutputDestination.RecordToThisPc)
            < Array.IndexOf(OutputDestination.All, OutputDestination.CustomSrt));
    }

    [Theory]
    [InlineData(OutputDestination.Twitch, "rtmps://ingest.global-contribute.live-video.net/app")]
    [InlineData(OutputDestination.YouTube, "rtmps://a.rtmps.youtube.com/live2")]
    [InlineData(OutputDestination.LocalTest, "rtmp://localhost/live")]
    [InlineData(OutputDestination.CustomSrt, "srt://127.0.0.1:9000")]
    [InlineData(OutputDestination.CustomWhip, "https://example.com/whip")]
    [InlineData(OutputDestination.RecordToThisPc, null)]
    [InlineData(OutputDestination.CustomRtmp, null)]
    public void SuggestedServerUrl_MatchesDestination(string destination, string? expected)
    {
        Assert.Equal(expected, OutputDestination.SuggestedServerUrl(destination));
    }

    [Theory]
    [InlineData(OutputDestination.Twitch, OutputProtocol.Rtmp)]
    [InlineData(OutputDestination.YouTube, OutputProtocol.Rtmp)]
    [InlineData(OutputDestination.LocalTest, OutputProtocol.Rtmp)]
    [InlineData(OutputDestination.CustomRtmp, OutputProtocol.Rtmp)]
    [InlineData(OutputDestination.CustomSrt, OutputProtocol.Srt)]
    [InlineData(OutputDestination.CustomWhip, OutputProtocol.Whip)]
    [InlineData(OutputDestination.RecordToThisPc, OutputProtocol.LocalFile)]
    public void ResolveProtocol_MatchesDestination(string destination, OutputProtocol expected)
    {
        Assert.Equal(expected, OutputDestination.ResolveProtocol(destination));
    }

    [Theory]
    [InlineData("rtmp://live.twitch.tv/app", OutputDestination.Twitch)]
    [InlineData("rtmps://a.rtmps.youtube.com/live2", OutputDestination.YouTube)]
    [InlineData("srt://encoder.example:9000", OutputDestination.CustomSrt)]
    [InlineData("whip://edge.example/whip/endpoint", OutputDestination.CustomWhip)]
    [InlineData("https://edge.example/whip/endpoint", OutputDestination.CustomWhip)]
    [InlineData("rtmp://localhost/live", OutputDestination.LocalTest)]
    public void InferFromServerUrl_MatchesKnownHostsAndSchemes(string url, string expected)
    {
        Assert.Equal(expected, OutputDestination.InferFromServerUrl(url));
    }

    [Fact]
    public void ProtocolLabel_IsSecondaryHint_NotPrimaryChoice()
    {
        Assert.Equal("RTMPS", OutputDestination.ProtocolLabel(OutputDestination.Twitch));
        Assert.Equal("SRT", OutputDestination.ProtocolLabel(OutputDestination.CustomSrt));
        Assert.Equal("WHIP", OutputDestination.ProtocolLabel(OutputDestination.CustomWhip));
        Assert.Equal("Local file", OutputDestination.ProtocolLabel(OutputDestination.RecordToThisPc));
    }

    [Fact]
    public void Honesty_DocumentsReceiverProofGap()
    {
        Assert.Contains("receiver", OutputDestination.NonRtmpReceiverHonesty, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("SRT", OutputDestination.NonRtmpReceiverHonesty, StringComparison.Ordinal);
        Assert.Contains("WHIP", OutputDestination.NonRtmpReceiverHonesty, StringComparison.Ordinal);
        Assert.DoesNotContain("PulseCast Dev soak evidence", OutputDestination.NonRtmpReceiverHonesty, StringComparison.Ordinal);
    }
}
