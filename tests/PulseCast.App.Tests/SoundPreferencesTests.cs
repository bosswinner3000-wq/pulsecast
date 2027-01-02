using PulseCast.App.Models;
using PulseCast.App.Services;
using Xunit;

namespace PulseCast.App.Tests;

[Collection("PulseCastConfigFile")]
public class SoundPreferencesTests : IDisposable
{
    private static readonly SoundPreferences Chosen = new() {
        MicrophoneId = "usb-mic", MicrophoneVolume = 40, ComputerMuted = true,
        MicrophoneMuted = true, PhoneMuted = true, PhoneMutedByHotkey = true
    };

    public SoundPreferencesTests() => Clean();
    public void Dispose() => Clean();

    private static void Clean()
    {
        SafeMode.IsActive = false;
        StreamKeyStore.ResetForTests();
        File.Delete(ConfigurationService.ConfigFilePath);
    }

    [Fact]
    public void EverySavePath_KeepsSoundChoices()
    {
        var session = new PreferencesSession();
        Assert.True(PreferencesSession.TrySaveSound(Chosen));
        var config = StreamConfig.FromPreferences(session.Load().Preferences);

        Assert.Null(PreferencesSession.TrySaveSettings(config, true));
        Assert.Equal(Chosen, ConfigurationService.Load().Sound);
        Assert.Null(PreferencesSession.TrySaveAdvancedVisible(false));
        Assert.Null(PreferencesSession.CompleteFirstRun());
        Assert.True(session.TryChangeReuse(StreamKeySlot.Primary, false, false, null, out _));
        Assert.Equal(Chosen, ConfigurationService.Load().Sound);
        ConfigurationService.Save(config);
        Assert.Equal(Chosen, ConfigurationService.Load().Sound);
        session.SaveForStart(config, false, false, false);
        Assert.Equal(Chosen, ConfigurationService.Load().Sound);
    }

    [Fact]
    public void Defaults_AddNothingToTheFile_AndLimitsApply()
    {
        ConfigurationService.Save(new StreamPreferences { Sound = new SoundPreferences() });
        Assert.DoesNotContain("\"Sound\"", File.ReadAllText(ConfigurationService.ConfigFilePath));

        ConfigurationService.Save(new StreamPreferences { Sound = new SoundPreferences { MicrophoneVolume = 400, ComputerVolume = -5 } });
        var saved = ConfigurationService.Load().Sound!;
        Assert.Equal(100, saved.MicrophoneVolume);
        Assert.Equal(0, saved.ComputerVolume);
    }

    [Fact]
    public void SafeMode_KeepsMutesAndWritesNothing()
    {
        Assert.True(PreferencesSession.TrySaveSound(Chosen));
        SafeMode.IsActive = true;
        var loaded = new PreferencesSession().Load().Preferences.Sound!;
        Assert.Null(loaded.MicrophoneId);
        Assert.True(loaded.ComputerMuted);
        Assert.False(PreferencesSession.TrySaveSound(null));
        Assert.Equal(Chosen, ConfigurationService.Load().Sound);
    }
}
