using PulseCast.App.Services;
using Xunit;

namespace PulseCast.App.Tests;

public class StreamingPlatformTests
{
    [Theory]
    [InlineData(StreamingPlatform.Twitch, "rtmp://live.twitch.tv/app")]
    [InlineData(StreamingPlatform.YouTube, "rtmp://a.rtmp.youtube.com/live2")]
    [InlineData(StreamingPlatform.LocalTest, "rtmp://localhost/live")]
    [InlineData(StreamingPlatform.Custom, null)]
    public void SuggestedServerUrl_MatchesPlatform(string platform, string? expected)
    {
        Assert.Equal(expected, StreamingPlatform.SuggestedServerUrl(platform));
    }

    [Theory]
    [InlineData("rtmp://live.twitch.tv/app", StreamingPlatform.Twitch)]
    [InlineData("rtmps://a.rtmp.youtube.com/live2", StreamingPlatform.YouTube)]
    [InlineData("rtmp://localhost/live", StreamingPlatform.LocalTest)]
    [InlineData("rtmp://ingest.example.com/live", StreamingPlatform.Custom)]
    public void InferFromServerUrl_MatchesKnownHosts(string url, string expected)
    {
        Assert.Equal(expected, StreamingPlatform.InferFromServerUrl(url));
    }
}
