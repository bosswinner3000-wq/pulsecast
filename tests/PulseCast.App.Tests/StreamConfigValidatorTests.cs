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
    [InlineData("srt://127.0.0.1:9000")]
    [InlineData("srt://encoder.example:9000")]
    public void ValidateUrl_AcceptsSrt(string url)
    {
        Assert.Null(StreamConfigValidator.ValidateUrl(url, PulseCast.App.Services.OutputProtocol.Srt));
    }

    [Theory]
    [InlineData("https://example.com/whip")]
    [InlineData("https://edge.example/whip/endpoint")]
    [InlineData("http://localhost:8080/whip")]
    [InlineData("http://127.0.0.1/whip")]
    public void ValidateUrl_AcceptsWhip(string url)
    {
        Assert.Null(StreamConfigValidator.ValidateUrl(url, PulseCast.App.Services.OutputProtocol.Whip));
    }

    [Theory]
    [InlineData("whip://edge.example/whip/endpoint")]
    [InlineData("whips://edge.example/whip/endpoint")]
    [InlineData("http://example.com/whip")]
    public void ValidateUrl_RejectsUnsafeWhipSchemes(string url)
    {
        Assert.NotNull(StreamConfigValidator.ValidateUrl(url, PulseCast.App.Services.OutputProtocol.Whip));
    }

    [Fact]
    public void TryValidate_Whip_RejectsBearerTokenOverPlainHttp()
    {
        var config = new StreamConfig
        {
            Destination = PulseCast.App.Services.OutputDestination.CustomWhip,
            ServerUrl = "http://127.0.0.1:8080/whip",
            StreamKey = "local-token",
            Encoder = "Windows",
            BitrateKbps = 2500
        };

        Assert.False(StreamConfigValidator.TryValidate(config, out var error));
        Assert.Contains("http://", error, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("local-token", error, StringComparison.Ordinal);
    }

    [Fact]
    public void JoinDestination_Srt_DoesNotDuplicateExistingStreamId()
    {
        var joined = StreamConfigValidator.JoinDestination(
            "srt://127.0.0.1:9000?streamid=already-set",
            "live/demo",
            PulseCast.App.Services.OutputProtocol.Srt);

        Assert.Contains("streamid=already-set", joined, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("live%2Fdemo", joined, StringComparison.Ordinal);
        Assert.Equal(1, joined.Split("streamid=", StringSplitOptions.None).Length - 1);
    }

    [Fact]
    public void TryValidate_RecordToThisPc_RequiresMp4Path_NotStreamKey()
    {
        var config = new StreamConfig
        {
            Destination = PulseCast.App.Services.OutputDestination.RecordToThisPc,
            RecordLocally = true,
            LocalRecordingPath = @"C:\Videos\PulseCast\copy.mp4",
            ServerUrl = string.Empty,
            StreamKey = string.Empty,
            Encoder = "Windows",
            BitrateKbps = 2500
        };

        Assert.True(StreamConfigValidator.TryValidate(config, out var error), error);
    }

    [Fact]
    public void JoinDestination_Srt_AddsStreamId()
    {
        var joined = StreamConfigValidator.JoinDestination(
            "srt://127.0.0.1:9000",
            "live/demo",
            PulseCast.App.Services.OutputProtocol.Srt);

        Assert.StartsWith("srt://127.0.0.1:9000", joined, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("streamid=", joined, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("live%2Fdemo", joined, StringComparison.Ordinal);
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
