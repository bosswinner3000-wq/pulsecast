using PulseCast.App.Capture;
using PulseCast.App.Models;
using PulseCast.App.Services;
using PulseCast.App.Validation;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>
/// Milestone 5.2: both publish lanes keep the FFmpeg 8+ WHIP/SRT/tee rules,
/// and second-destination secrets stay out of diagnostics and preferences.
/// </summary>
[Collection("PulseCastConfigFile")]
public class DualOutputFfmpegAndSecurityTests
{
    [Fact]
    public void EscapeTeeOptionValue_DoublesEscapesForColonBracketAndBackslash_SingleEscapesPipe()
    {
        Assert.Equal("plain-token", FfmpegCommandBuilder.EscapeTeeOptionValue("plain-token"));
        Assert.Equal("tok\\\\:en", FfmpegCommandBuilder.EscapeTeeOptionValue("tok:en"));
        Assert.Equal("tok\\\\]en", FfmpegCommandBuilder.EscapeTeeOptionValue("tok]en"));
        Assert.Equal("tok\\|en", FfmpegCommandBuilder.EscapeTeeOptionValue("tok|en"));
        Assert.Equal("tok\\\\\\\\en", FfmpegCommandBuilder.EscapeTeeOptionValue("tok\\en"));
        Assert.Equal("a\\\\:b\\\\]c", FfmpegCommandBuilder.EscapeTeeOptionValue("a:b]c"));
        Assert.DoesNotContain("\\\\|", FfmpegCommandBuilder.EscapeTeeOptionValue("tok|en"), StringComparison.Ordinal);
    }

    [Fact]
    public void BuildAlsoLaneConfig_Whip_UsesAuthorizationAfterInputs_Bf0_AndHttps()
    {
        var also = DualOutput.BuildAlsoLaneConfig(PrimaryWhipAlsoWhip(), new VerticalCanvas());
        var args = FfmpegCommandBuilder.BuildArgumentList(also).ToList();

        Assert.Contains("whip", args);
        Assert.Contains("-bf", args);
        Assert.Equal("0", args[args.IndexOf("-bf") + 1]);
        Assert.DoesNotContain("-headers", args);
        Assert.Contains("-authorization", args);
        var authIndex = args.IndexOf("-authorization");
        Assert.True(authIndex > args.LastIndexOf("-i"));
        Assert.Equal("also-whip-token", args[authIndex + 1]);
        Assert.Contains(args, a => a.Contains("1080x1920", StringComparison.Ordinal));
        Assert.DoesNotContain(args, a => a.Contains("1280x720", StringComparison.Ordinal));
    }

    [Fact]
    public void BuildAlsoLaneConfig_Srt_JoinsStreamIdOnce_AndUsesMpegTs()
    {
        var primary = PrimaryRtmp();
        primary.AlsoSendTo = OutputDestination.CustomSrt;
        primary.AlsoServerUrl = "srt://127.0.0.1:9000?streamid=already";
        primary.AlsoStreamKey = "second-srt-key";

        var also = DualOutput.BuildAlsoLaneConfig(primary, new VerticalCanvas());
        var args = FfmpegCommandBuilder.BuildArgumentList(also).ToList();
        var destination = args.Last();

        Assert.Contains("mpegts", args);
        Assert.Contains("streamid=already", destination, StringComparison.Ordinal);
        Assert.Equal(1, CountOccurrences(destination, "streamid="));
        Assert.DoesNotContain("second-srt-key", destination, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildArgumentList_PrimaryWhipSaveACopy_EscapesColonInTeeAuthorization()
    {
        var config = PrimaryWhipAlsoWhip();
        config.StreamKey = "pri:mary]token";
        config.RecordLocally = true;
        config.LocalRecordingPath = @"C:\Videos\PulseCast\whip-copy.mp4";
        config.AlsoSendTo = DualOutput.Off;

        var args = FfmpegCommandBuilder.BuildArgumentList(config).ToList();
        Assert.Contains("-flags", args);
        Assert.Equal("+global_header", args[args.IndexOf("-flags") + 1]);
        Assert.DoesNotContain("-authorization", args);
        var spec = args[args.IndexOf("tee") + 1];
        Assert.Contains("authorization=pri\\\\:mary\\\\]token", spec, StringComparison.Ordinal);
        Assert.DoesNotContain("authorization=pri\\:mary\\]token|", spec, StringComparison.Ordinal);
    }

    [Fact]
    public void DualDiagnosticSummaries_RedactPrimaryAndAlsoSecrets()
    {
        var primary = PrimaryWhipAlsoWhip();
        primary.AlsoServerUrl = "https://also.example.com/whip?token=also-query-secret";
        var also = DualOutput.BuildAlsoLaneConfig(primary, new VerticalCanvas());

        var primarySummary = FfmpegCommandBuilder.BuildDiagnosticSummary(primary);
        var alsoSummary = FfmpegCommandBuilder.BuildDiagnosticSummary(also);

        Assert.DoesNotContain("primary-whip-token", primarySummary, StringComparison.Ordinal);
        Assert.DoesNotContain("also-whip-token", alsoSummary, StringComparison.Ordinal);
        Assert.DoesNotContain("also-query-secret", alsoSummary, StringComparison.Ordinal);
        Assert.DoesNotContain("https://primary.example.com/whip", primarySummary, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("https://also.example.com/whip", alsoSummary, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("-authorization also-whip-token", alsoSummary, StringComparison.Ordinal);
    }

    [Fact]
    public void ValidateAlsoSendTo_RejectsWhipControlCharsHttpTokenAndWhipScheme_WithoutEchoingSecrets()
    {
        var control = PrimaryRtmp();
        control.AlsoSendTo = OutputDestination.CustomWhip;
        control.AlsoServerUrl = "https://also.example.com/whip";
        control.AlsoStreamKey = "bad\r\nalso-token";
        Assert.False(StreamConfigValidator.TryValidate(control, out var controlError));
        Assert.Contains("Also send to", controlError, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("control", controlError, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("bad", controlError, StringComparison.Ordinal);
        Assert.DoesNotContain("also-token", controlError, StringComparison.Ordinal);

        var httpToken = PrimaryRtmp();
        httpToken.AlsoSendTo = OutputDestination.CustomWhip;
        httpToken.AlsoServerUrl = "http://127.0.0.1:8080/whip";
        httpToken.AlsoStreamKey = "localhost-bearer";
        Assert.False(StreamConfigValidator.TryValidate(httpToken, out var httpError));
        Assert.Contains("plain http://", httpError, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("localhost-bearer", httpError, StringComparison.Ordinal);

        var whipScheme = PrimaryRtmp();
        whipScheme.AlsoSendTo = OutputDestination.CustomWhip;
        whipScheme.AlsoServerUrl = "whip://also.example.com/live";
        whipScheme.AlsoStreamKey = string.Empty;
        Assert.False(StreamConfigValidator.TryValidate(whipScheme, out var schemeError));
        Assert.Contains("https://", schemeError, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("whip://", schemeError, StringComparison.OrdinalIgnoreCase);

        var shortPass = PrimaryRtmp();
        shortPass.AlsoSendTo = OutputDestination.CustomSrt;
        shortPass.AlsoServerUrl = "srt://127.0.0.1:9000?passphrase=short";
        shortPass.AlsoStreamKey = "also-srt";
        Assert.False(StreamConfigValidator.TryValidate(shortPass, out var passError));
        Assert.Contains("passphrase", passError, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("short", passError, StringComparison.Ordinal);
    }

    [Fact]
    public void Save_StripsAlsoServerUrlQueryAndNeverWritesAlsoStreamKey()
    {
        ConfigurationService.Save(new StreamPreferences
        {
            ServerUrl = "rtmp://localhost/live",
            Encoder = "x264",
            BitrateKbps = 6000,
            Destination = OutputDestination.LocalTest,
            Platform = StreamingPlatform.LocalTest,
            AlsoSendTo = OutputDestination.CustomSrt,
            AlsoServerUrl = "srt://also.example:9000?passphrase=also-do-not-persist&streamid=xyz"
        });

        var raw = File.ReadAllText(ConfigurationService.ConfigFilePath);
        Assert.DoesNotContain("also-do-not-persist", raw, StringComparison.Ordinal);
        Assert.DoesNotContain("passphrase=", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("AlsoStreamKey", raw, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("srt://also.example:9000", raw, StringComparison.OrdinalIgnoreCase);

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
    public void AlsoLane_Rtmps_KeepsTlsVerifyFromPrimary()
    {
        var primary = PrimaryRtmp();
        primary.AlsoSendTo = OutputDestination.YouTube;
        primary.AlsoServerUrl = "rtmps://a.rtmps.youtube.com/live2";
        primary.AlsoStreamKey = "also-rtmps-key";
        primary.TlsVerify = true;
        primary.TlsCaFilePath = @"C:\certs\ca.pem";

        var also = DualOutput.BuildAlsoLaneConfig(primary, new VerticalCanvas());
        var args = FfmpegCommandBuilder.BuildArgumentList(also).ToList();

        Assert.Contains("-tls_verify", args);
        Assert.Equal("1", args[args.IndexOf("-tls_verify") + 1]);
        Assert.Contains("-ca_file", args);
        Assert.Contains("-verifyhost", args);
    }

    private static StreamConfig PrimaryRtmp() => new()
    {
        ServerUrl = "rtmp://localhost/live",
        StreamKey = "primary-key",
        Destination = OutputDestination.LocalTest,
        Encoder = "x264",
        BitrateKbps = 2500
    };

    private static StreamConfig PrimaryWhipAlsoWhip() => new()
    {
        ServerUrl = "https://primary.example.com/whip",
        StreamKey = "primary-whip-token",
        Destination = OutputDestination.CustomWhip,
        AlsoSendTo = OutputDestination.CustomWhip,
        AlsoServerUrl = "https://also.example.com/whip",
        AlsoStreamKey = "also-whip-token",
        Encoder = "x264",
        BitrateKbps = 2500
    };

    private static int CountOccurrences(string haystack, string needle)
    {
        var count = 0;
        var index = 0;
        while ((index = haystack.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += needle.Length;
        }

        return count;
    }
}
