using PulseCast.App.Models;
using PulseCast.App.Services;
using PulseCast.App.Validation;
using Xunit;

namespace PulseCast.App.Tests;

[Collection("PulseCastConfigFile")]
public sealed class DestinationFixTests : IDisposable
{
    private const string Srt = "srt://127.0.0.1:9000";
    private const string Passphrase = "dummy-passphrase-123";

    public DestinationFixTests() => File.Delete(ConfigurationService.ConfigFilePath);

    public void Dispose() => File.Delete(ConfigurationService.ConfigFilePath);

    [Fact]
    public void TeeTarget_EscapesApostrophesAndSeparators()
    {
        Assert.Equal(@"C:/O\'Brien/a\|b.mp4", FfmpegCommandBuilder.NormalizeTeeTarget(@"C:\O'Brien\a|b.mp4"));
    }

    [Theory]
    [InlineData("rtmp://localhost/live", "dummy?bandwidthtest=true", "rtmp://localhost/live/dummy?bandwidthtest=true")]
    [InlineData("rtmp://localhost/live", "dummy?s_bl=1&s_sw=0&a=AbC_d-1", "rtmp://localhost/live/dummy?s_bl=1&s_sw=0&a=AbC_d-1")]
    [InlineData("rtmp://localhost/live?x=1", "dummy?y=2", "rtmp://localhost/live/dummy?x=1&y=2")]
    [InlineData("rtmp://localhost/live", "dummy?sig=ab%2Bcd", "rtmp://localhost/live/dummy?sig=ab%2Bcd")]
    [InlineData("rtmp://localhost/live", "dummy?a=b c#d|e", "rtmp://localhost/live/dummy?a=b%20c%23d%7Ce")]
    public void JoinDestination_KeepsTheKeyQuery(string server, string key, string expected)
    {
        Assert.Equal(expected, StreamConfigValidator.JoinDestination(server, key));
    }

    [Fact]
    public void Redact_MasksBothPartsOfAKeyWithAQuery()
    {
        const string key = "dummykey?sig=s3cr3tvalue&other=x y";
        var joined = StreamConfigValidator.JoinDestination("rtmp://localhost/live", key);
        var playpath = joined["rtmp://localhost/live/".Length..];

        var text = DiagnosticRedactor.Redact(
            $"full {key} sent {playpath} name dummykey query sig=s3cr3tvalue&other=x y value s3cr3tvalue", key);

        Assert.DoesNotContain("dummykey", text);
        Assert.DoesNotContain("s3cr3tvalue", text);
        Assert.DoesNotContain("x%20y", text);
        Assert.DoesNotContain("x y", text);
    }

    [Fact]
    public void SrtEncryption_IsRequiredAgainAfterRestart()
    {
        new PreferencesSession().SaveForStart(SrtConfig($"{Srt}?passphrase={Passphrase}"), false, false, false);
        Assert.DoesNotContain(Passphrase, File.ReadAllText(ConfigurationService.ConfigFilePath));

        var settings = new OutputSettings(new PreferencesSession().Load().Preferences) { StreamKey = "dummy" };
        Assert.False(StreamConfigValidator.TryValidate(settings.BuildConfig(), out var error));
        Assert.Contains("passphrase", error);

        // Saving settings without the passphrase must not forget it.
        Assert.Null(PreferencesSession.TrySaveSettings(settings.BuildConfig(), false));
        Assert.Null(PreferencesSession.TrySaveAdvancedVisible(true));
        settings = new OutputSettings(new PreferencesSession().Load().Preferences) { StreamKey = "dummy" };
        Assert.False(StreamConfigValidator.TryValidate(settings.BuildConfig(), out _));

        settings.ServerUrl = $"{Srt}?passphrase={Passphrase}";
        Assert.True(StreamConfigValidator.TryValidate(settings.BuildConfig(), out error), error);
    }

    [Fact]
    public void SrtEncryption_IsRequiredAgainOnTheSecondDestination()
    {
        var config = new StreamConfig
        {
            StreamKey = "dummy",
            AlsoSendTo = OutputDestination.CustomSrt,
            AlsoServerUrl = $"{Srt}?passphrase={Passphrase}",
            AlsoStreamKey = "dummy2"
        };
        new PreferencesSession().SaveForStart(config, false, false, false);

        var settings = new OutputSettings(new PreferencesSession().Load().Preferences)
        {
            StreamKey = "dummy",
            AlsoStreamKey = "dummy2"
        };
        Assert.False(StreamConfigValidator.TryValidate(settings.BuildConfig(), out var error));
        Assert.StartsWith("Also send to: ", error);
        Assert.Contains("passphrase", error);
    }

    [Fact]
    public void SrtWithoutEncryption_StaysUsableAfterRestart()
    {
        new PreferencesSession().SaveForStart(SrtConfig(Srt + "?latency=200000"), false, false, false);
        var settings = new OutputSettings(new PreferencesSession().Load().Preferences) { StreamKey = "dummy" };
        Assert.True(StreamConfigValidator.TryValidate(settings.BuildConfig(), out var error), error);
    }

    [Fact]
    public void SrtEncryption_DoesNotFollowAnotherServer()
    {
        new PreferencesSession().SaveForStart(SrtConfig($"{Srt}?passphrase={Passphrase}"), false, false, false);
        var settings = new OutputSettings(new PreferencesSession().Load().Preferences)
        {
            StreamKey = "dummy",
            ServerUrl = "srt://127.0.0.1:9100"
        };
        Assert.True(StreamConfigValidator.TryValidate(settings.BuildConfig(), out var error), error);

        settings.ServerUrl = Srt;
        Assert.False(StreamConfigValidator.TryValidate(settings.BuildConfig(), out _));
    }

    [Fact]
    public void DiagnosticSummary_HidesTheWholeAddressAfterAnApostrophe()
    {
        var config = new StreamConfig
        {
            ServerUrl = "rtmp://localhost/li've/hidden-app",
            StreamKey = "dummy?sig=hidden-signature",
            RecordLocally = true,
            LocalRecordingPath = @"C:\recordings\a.mp4"
        };
        var summary = FfmpegCommandBuilder.BuildDiagnosticSummary(config);
        Assert.DoesNotContain("hidden", summary);
    }

    [Fact]
    public void Redact_MasksWholeAddressesBeforeKeyParts()
    {
        var config = new StreamConfig
        {
            ServerUrl = "rtmp://localhost/live?sig=dummy-server-secret",
            StreamKey = "rtmp?bandwidthtest=true"
        };
        Assert.DoesNotContain("dummy-server-secret", FfmpegCommandBuilder.BuildDiagnosticSummary(config));
        Assert.Equal("name ***", DiagnosticRedactor.Redact("name rtmp", config.StreamKey));
    }

    [Fact]
    public void Redact_MasksKeyPartsWhenTheQueryHoldsAnAddress()
    {
        Assert.Equal(
            "name ***",
            DiagnosticRedactor.Redact("name dummykey", "dummykey?next=https://example.com/x"));
    }

    [Fact]
    public void Redact_MasksTheEncodedKeyBeforeAnAddressInsideIt()
    {
        const string key = "dummy?sig=abc&next=https://example.com/x&x=a b";
        Assert.Equal(
            "sent ***",
            DiagnosticRedactor.Redact("sent dummy?sig=abc&next=https://example.com/x&x=a%20b", key));
        Assert.DoesNotContain(
            "server-secret",
            DiagnosticRedactor.Redact("rtmp://localhost/live/k?server-secret", "k?rtmp"));
        Assert.DoesNotContain(
            "server-secret",
            DiagnosticRedactor.Redact("rtmp://localhost/live?sig=server-secret", "publish?rtmp://localhost"));
    }

    [Theory]
    [InlineData("srt://127.0.0.1:9000/")]
    [InlineData("srt://127.0.0.1:9000/live")]
    [InlineData("SRT://127.0.0.1:9000?latency=1")]
    public void SrtEncryption_FollowsTheServerAcrossPathsAndOutputs(string same)
    {
        var settings = new OutputSettings(new StreamPreferences
        {
            Destination = OutputDestination.CustomSrt,
            ServerUrl = Srt,
            SrtEncryptionRequired = true,
            AlsoSendTo = OutputDestination.CustomSrt,
            AlsoServerUrl = same
        }) { ServerUrl = same };

        Assert.True(settings.BuildConfig().SrtEncryptionRequired);
        Assert.True(settings.BuildConfig().AlsoSrtEncryptionRequired);

        settings.StopRequiringSrtEncryption(also: true);
        Assert.False(settings.BuildConfig().SrtEncryptionRequired);
        Assert.False(settings.BuildConfig().AlsoSrtEncryptionRequired);
    }

    [Fact]
    public void DiagnosticSummary_MasksAWhipTokenWithAnEscapedApostrophe()
    {
        var config = new StreamConfig
        {
            Destination = OutputDestination.CustomWhip,
            ServerUrl = "https://example.com/whip",
            StreamKey = @"dummy\' credential-tail"
        };
        Assert.Null(StreamConfigValidator.ValidateWhipToken(config.StreamKey, config.ServerUrl));
        Assert.DoesNotContain("credential-tail", FfmpegCommandBuilder.BuildDiagnosticSummary(config));
    }

    [Theory]
    [InlineData("PASSPHRASE")]
    [InlineData("Passphrase")]
    [InlineData("%70assphrase")]
    public void SrtPassphrase_MustBeSpelledExactly(string name)
    {
        var url = $"{Srt}?{name}={Passphrase}";
        Assert.False(SrtEncryption.HasPassphrase(url));
        var config = SrtConfig(url);
        Assert.False(StreamConfigValidator.TryValidate(config, out var error));
        Assert.Contains("passphrase", error);
        Assert.DoesNotContain(Passphrase, error);
    }

    private static StreamConfig SrtConfig(string url) => new()
    {
        Destination = OutputDestination.CustomSrt,
        ServerUrl = url,
        StreamKey = "dummy"
    };
}
