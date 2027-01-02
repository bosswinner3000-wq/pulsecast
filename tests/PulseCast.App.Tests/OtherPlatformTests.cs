using System.Drawing;
using System.Runtime.ExceptionServices;
using System.Windows.Forms;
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

    [Fact]
    public void MainForm_ClearsPresetsKeepsTypedAndShowsHint() => RunSta(() =>
    {
        using var form = Open();
        T Find<T>(string name) where T : Control => (T)form.Controls.Find(name, true)[0];
        var destination = Find<ComboBox>("destinationComboBox");
        var url = Find<TextBox>("serverUrlTextBox");
        var label = Find<Label>("serverUrlLabel");

        destination.SelectedItem = OutputDestination.Twitch;
        Assert.DoesNotContain(OutputDestination.OtherPlatformHint, label.Text);
        destination.SelectedItem = Other;
        Application.DoEvents();
        Assert.Equal(string.Empty, url.Text);
        Assert.True(url.Visible);
        Assert.Contains(OutputDestination.OtherPlatformHint, label.Text);
        Assert.Contains(OutputDestination.OtherPlatformHint, label.AccessibleName);

        destination.SelectedItem = OutputDestination.Twitch;
        url.Text = Typed;
        destination.SelectedItem = Other;
        Assert.Equal(Typed, url.Text);

        var also = Find<ComboBox>("alsoSendToComboBox");
        var alsoUrl = Find<TextBox>("alsoServerUrlTextBox");
        also.SelectedItem = OutputDestination.YouTube;
        also.SelectedItem = Other;
        Assert.Equal(string.Empty, alsoUrl.Text);
        Assert.Contains(OutputDestination.OtherPlatformHint, Find<Label>("alsoServerUrlLabel").Text);
        also.SelectedItem = OutputDestination.YouTube;
        alsoUrl.Text = Typed;
        also.SelectedItem = Other;
        Assert.Equal(Typed, alsoUrl.Text);
    });

    [Fact]
    public void MainForm_LoadsLegacyChoiceWithoutClearing()
    {
        SaveLegacy();
        RunSta(() =>
        {
            using var form = Open();
            T Find<T>(string name) where T : Control => (T)form.Controls.Find(name, true)[0];
            Assert.Equal(Other, Find<ComboBox>("destinationComboBox").SelectedItem);
            Assert.Equal("rtmp://localhost/live", Find<TextBox>("serverUrlTextBox").Text);
            Assert.Equal(Other, Find<ComboBox>("alsoSendToComboBox").SelectedItem);
            Assert.Equal("rtmps://a.rtmps.youtube.com/live2", Find<TextBox>("alsoServerUrlTextBox").Text);
        });
    }

    [Fact]
    public void FirstRunGuide_OffersOtherPlatform() => RunSta(() =>
    {
        using var guide = new FirstRunGuideForm { StartPosition = FormStartPosition.Manual, Location = new Point(-4000, -4000) };
        guide.Show();
        var next = guide.Controls.OfType<Button>().First(b => b.AccessibleName == "Continue first-run setup");
        next.PerformClick();
        next.PerformClick();
        var box = guide.Controls.OfType<ComboBox>().First(b => b.AccessibleName == "Destination");
        box.SelectedItem = Other;
        next.PerformClick();
        Assert.Equal(Other, OutputDestination.FromPlatform(guide.SelectedPlatform, guide.SuggestedServerUrl));
        Assert.Contains(guide.Controls.OfType<Label>(), l => l.Text.Contains("server address", StringComparison.Ordinal));
    });

    private static MainForm Open()
    {
        var form = new MainForm { SuppressFirstRunGuide = true, StartPosition = FormStartPosition.Manual, Location = new Point(-4000, -4000) };
        form.Show();
        Application.DoEvents();
        return form;
    }

    private static void RunSta(Action action)
    {
        ExceptionDispatchInfo? error = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { error = ExceptionDispatchInfo.Capture(ex); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(25)), "STA test timed out.");
        error?.Throw();
    }
}
