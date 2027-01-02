using PulseCast.App.Models;
using PulseCast.App.Services;
using PulseCast.App.Validation;
using Xunit;

namespace PulseCast.App.Tests;

[Collection("PulseCastConfigFile")]
public class MoreOutputsSecurityTests
{
    [Fact]
    public void ValidateUrl_Srt_RejectsShortPassphraseWithoutEchoingIt()
    {
        const string passphrase = "short";
        var error = StreamConfigValidator.ValidateUrl(
            "srt://127.0.0.1:9000?passphrase=" + passphrase,
            OutputProtocol.Srt);

        Assert.NotNull(error);
        Assert.Contains("passphrase", error, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(passphrase, error, StringComparison.Ordinal);
    }

    [Fact]
    public void ValidateUrl_Srt_AcceptsPassphraseWithinBounds()
    {
        Assert.Null(StreamConfigValidator.ValidateUrl(
            "srt://127.0.0.1:9000?passphrase=abcdefghij",
            OutputProtocol.Srt));
    }

    [Fact]
    public void TryValidate_Whip_RejectsOversizedTokenWithoutEchoingIt()
    {
        var token = new string('t', StreamConfigValidator.MaxWhipTokenLength + 1);
        var config = new StreamConfig
        {
            Destination = OutputDestination.CustomWhip,
            ServerUrl = "https://example.com/whip",
            StreamKey = token,
            Encoder = "Windows",
            BitrateKbps = 2500
        };

        Assert.False(StreamConfigValidator.TryValidate(config, out var error));
        Assert.Contains("WHIP token", error, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(token, error, StringComparison.Ordinal);
    }

    [Fact]
    public void TryValidate_Whip_AllowsEmptyOptionalToken()
    {
        var config = new StreamConfig
        {
            Destination = OutputDestination.CustomWhip,
            ServerUrl = "https://example.com/whip",
            StreamKey = string.Empty,
            Encoder = "Windows",
            BitrateKbps = 2500
        };

        Assert.True(StreamConfigValidator.TryValidate(config, out var error), error);
    }

    [Fact]
    public void DiagnosticSummary_RedactsSrtPassphraseStreamIdAndWhipBearer()
    {
        var srt = new StreamConfig
        {
            Destination = OutputDestination.CustomSrt,
            ServerUrl = "srt://127.0.0.1:9000?passphrase=super-secret-pass",
            StreamKey = "live/demo",
            Encoder = "Windows",
            BitrateKbps = 2500
        };
        var srtSummary = FfmpegCommandBuilder.BuildDiagnosticSummary(srt);
        Assert.DoesNotContain("super-secret-pass", srtSummary, StringComparison.Ordinal);
        Assert.DoesNotContain("live/demo", srtSummary, StringComparison.Ordinal);
        Assert.DoesNotContain("srt://", srtSummary, StringComparison.OrdinalIgnoreCase);

        var whip = new StreamConfig
        {
            Destination = OutputDestination.CustomWhip,
            ServerUrl = "https://example.com/whip/endpoint",
            StreamKey = "whip-bearer-token",
            Encoder = "Windows",
            BitrateKbps = 2500
        };
        var whipSummary = FfmpegCommandBuilder.BuildDiagnosticSummary(whip);
        Assert.DoesNotContain("whip-bearer-token", whipSummary, StringComparison.Ordinal);
        Assert.DoesNotContain("-authorization whip-bearer-token", whipSummary, StringComparison.Ordinal);
        Assert.DoesNotContain("https://example.com/whip", whipSummary, StringComparison.OrdinalIgnoreCase);

        whip.RecordLocally = true;
        whip.LocalRecordingPath = @"C:\Videos\PulseCast\whip-copy.mp4";
        var teeSummary = FfmpegCommandBuilder.BuildDiagnosticSummary(whip);
        Assert.DoesNotContain("whip-bearer-token", teeSummary, StringComparison.Ordinal);
        Assert.DoesNotContain("authorization=whip-bearer-token", teeSummary, StringComparison.Ordinal);
    }

    [Fact]
    public void TryValidate_Whip_RejectsControlCharactersInTokenWithoutEchoingIt()
    {
        const string token = "bad\r\ntoken";
        var config = new StreamConfig
        {
            Destination = OutputDestination.CustomWhip,
            ServerUrl = "https://example.com/whip",
            StreamKey = token,
            Encoder = "Windows",
            BitrateKbps = 2500
        };

        Assert.False(StreamConfigValidator.TryValidate(config, out var error));
        Assert.Contains("control", error, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(token, error, StringComparison.Ordinal);
    }

    [Fact]
    public void Redact_MasksPassphraseQueryAndBearerHeaderEvenWithoutKnownSecretList()
    {
        var redacted = DiagnosticRedactor.Redact(
            "srt://host:9000?passphrase=plain-secret Authorization: Bearer tok_live_123 -authorization whip-secret authorization=tee-secret");

        Assert.DoesNotContain("plain-secret", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("tok_live_123", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("whip-secret", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("tee-secret", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("srt://", redacted, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Save_StripsSrtPassphraseQueryFromPersistedUrl()
    {
        ConfigurationService.Save(new StreamPreferences
        {
            ServerUrl = "srt://encoder.example:9000?passphrase=do-not-persist&streamid=abc",
            Encoder = "Windows",
            BitrateKbps = 6000,
            Destination = OutputDestination.CustomSrt,
            Platform = StreamingPlatform.Custom
        });

        var raw = File.ReadAllText(ConfigurationService.ConfigFilePath);
        Assert.DoesNotContain("do-not-persist", raw, StringComparison.Ordinal);
        Assert.DoesNotContain("passphrase=", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("streamid=", raw, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("srt://encoder.example:9000", raw, StringComparison.OrdinalIgnoreCase);

        try
        {
            File.Delete(ConfigurationService.ConfigFilePath);
        }
        catch
        {
            // best effort
        }
    }

    [Fact]
    public void BuildArgumentList_SrtSaveACopy_DoesNotApplyRtmpsTlsFlags()
    {
        var config = new StreamConfig
        {
            Destination = OutputDestination.CustomSrt,
            ServerUrl = "srt://127.0.0.1:9000",
            StreamKey = "pub",
            Encoder = "Windows",
            BitrateKbps = 2500,
            RecordLocally = true,
            LocalRecordingPath = @"C:\Videos\PulseCast\srt-copy.mp4",
            TlsVerify = true
        };

        var args = FfmpegCommandBuilder.BuildArgumentList(config).ToList();
        Assert.DoesNotContain("-tls_verify", args);
        var spec = args[args.IndexOf("tee") + 1];
        Assert.DoesNotContain("tls_verify", spec, StringComparison.Ordinal);
        Assert.Contains("f=mpegts:onfail=abort", spec, StringComparison.Ordinal);
    }
}
