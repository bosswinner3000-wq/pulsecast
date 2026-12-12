using Xunit;
using PulseCast.App.Models;
using PulseCast.App.Validation;

namespace PulseCast.App.Tests;

public class StreamConfigValidatorTests
{
    [Theory]
    [InlineData("rtmp://localhost/live")]
    [InlineData("rtmps://ingest.example.com:443/app")]
    [InlineData("rtmp://127.0.0.1/live")]
    public void ValidateUrl_AcceptsValidDestinations(string url)
    {
        Assert.Null(StreamConfigValidator.ValidateUrl(url));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(" http://example.com/live")]
    [InlineData("rtmp://example.com/live ")]
    [InlineData("rtmp://exam ple.com/live")]
    [InlineData("http://localhost/live")]
    [InlineData("rtmp://user:pass@localhost/live")]
    [InlineData("rtmp://localhost/live#frag")]
    [InlineData("not-a-uri")]
    public void ValidateUrl_RejectsInvalidDestinations(string? url)
    {
        Assert.NotNull(StreamConfigValidator.ValidateUrl(url));
    }

    [Fact]
    public void JoinDestination_EncodesKeyAndPreservesQuery()
    {
        var joined = StreamConfigValidator.JoinDestination(
            "rtmp://localhost/live?token=abc",
            "key with spaces/unicode-キー");

        Assert.Contains("key%20with%20spaces%2Funicode-%E3%82%AD%E3%83%BC", joined, StringComparison.Ordinal);
        Assert.Contains("token=abc", joined, StringComparison.Ordinal);
        Assert.StartsWith("rtmp://localhost/live/", joined, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TryValidate_RequiresEncoderBitrateAndKey()
    {
        var config = new StreamConfig
        {
            ServerUrl = "rtmp://localhost/live",
            StreamKey = "secret",
            Encoder = "bad",
            BitrateKbps = 100
        };

        Assert.False(StreamConfigValidator.TryValidate(config, out var error));
        Assert.Contains("Encoder", error, StringComparison.OrdinalIgnoreCase);
    }
}
