using System.Drawing;
using PulseCast.App.Models;
using PulseCast.App.Services;
using Xunit;

namespace PulseCast.App.Tests;

[Collection("PulseCastConfigFile")]
public class OtherPlatformTests : IDisposable
{
    private const string Other = "Other platform";
    private const string Typed = "rtmps://ingest.example.com/live";

    public OtherPlatformTests() => File.Delete(ConfigurationService.ConfigFilePath);

    public void Dispose() => File.Delete(ConfigurationService.ConfigFilePath);

    private static void SaveLegacy() => File.WriteAllText(ConfigurationService.ConfigFilePath, """
        {
          "ServerUrl": "rtmp://localhost/live",
          "Destination": "Custom RTMP / RTMPS",
          "Platform": "Custom",
          "AlsoSendTo": "Custom RTMP / RTMPS",
          "AlsoServerUrl": "rtmps://a.rtmps.youtube.com/live2",
          "FirstRunCompleted": true
        }
        """);

    [Fact]
    public void Choices_UseOtherPlatform_AndKeepSrtAndWhip()
    {
        Assert.Contains(Other, OutputDestination.All);
        Assert.Contains(Other, DualOutput.AlsoSendToChoices);
        Assert.Contains(Other, StreamingPlatform.All);
        Assert.Contains("Custom SRT", OutputDestination.All);
        Assert.Contains("Custom WHIP", OutputDestination.All);
        Assert.DoesNotContain("Custom RTMP / RTMPS", OutputDestination.All);
        Assert.DoesNotContain("Custom", StreamingPlatform.All);
    }

    [Theory]
    [InlineData(OutputDestination.Twitch)]
    [InlineData(OutputDestination.YouTube)]
    [InlineData(OutputDestination.LocalTest)]
    [InlineData(OutputDestination.CustomSrt)]
    [InlineData(OutputDestination.CustomWhip)]
    public void SwitchingToOther_ClearsPresetAddresses(string preset)
    {
        var url = OutputDestination.SuggestedServerUrl(preset)!;
        Assert.Equal(string.Empty, OutputSettingsRules.ServerUrlAfterChange(Other, url));
        Assert.Equal(string.Empty, OutputSettingsRules.AlsoServerUrlAfterChange(Other, url));
    }

    [Theory]
    [InlineData(Typed)]
    [InlineData("rtmp://localhost/my-own-path")]
    [InlineData("rtmp://localhost/LIVE")]
    public void SwitchingToOther_KeepsTypedAddresses(string url)
    {
        Assert.Equal(url, OutputSettingsRules.ServerUrlAfterChange(Other, url));
        Assert.Equal(url, OutputSettingsRules.AlsoServerUrlAfterChange(Other, url));
    }

    [Fact]
    public void PresetMatch_IgnoresSchemeAndHostCase() =>
        Assert.True(OutputDestination.IsPresetServerUrl("RTMP://LocalHost/live"));

    [Fact]
    public void BlankSavedAddress_StaysBlankOnlyForOtherPlatform()
    {
        ConfigurationService.Save(new StreamPreferences { Destination = Other, Platform = Other, ServerUrl = string.Empty });
        Assert.Equal(string.Empty, new PreferencesSession().Load().Preferences.ServerUrl);

        var twitch = new StreamPreferences { Destination = OutputDestination.Twitch, ServerUrl = string.Empty };
        PreferencesSession.Normalize(twitch);
        Assert.Equal("rtmp://localhost/live", twitch.ServerUrl);
    }

    [Fact]
    public void OtherDestinations_KeepTheirBehavior()
    {
        const string url = "rtmp://localhost/live";
        Assert.Equal(url, OutputSettingsRules.ServerUrlAfterChange(OutputDestination.RecordToThisPc, url));
        Assert.Equal(url, OutputSettingsRules.AlsoServerUrlAfterChange(DualOutput.Off, url));
    }

    [Fact]
    public void LegacySavedValues_MapToOtherPlatform_AndKeepAddresses()
    {
        SaveLegacy();
        var raw = ConfigurationService.Load();
        Assert.Equal(Other, raw.Destination);
        Assert.Equal(Other, raw.Platform);
        Assert.Equal(Other, raw.AlsoSendTo);

        var settings = new OutputSettings(new PreferencesSession().Load().Preferences);
        Assert.Equal(Other, settings.Destination);
        Assert.Equal(Other, settings.AlsoSendTo);
        Assert.Equal("rtmp://localhost/live", settings.ServerUrl);
        Assert.Equal("rtmps://a.rtmps.youtube.com/live2", settings.AlsoServerUrl);

        var legacy = new StreamPreferences { Destination = "Custom RTMP / RTMPS", Platform = "Custom", AlsoSendTo = "Custom RTMP / RTMPS" };
        var config = StreamConfig.FromPreferences(legacy);
        Assert.Equal(Other, config.Destination);
        Assert.Equal(Other, config.Platform);
        Assert.Equal(Other, config.AlsoSendTo);
        PreferencesSession.Normalize(legacy);
        Assert.Equal(Other, legacy.Destination);
        Assert.Equal(Other, legacy.AlsoSendTo);
    }
}
