using PulseCast.App.Models;
using PulseCast.App.Services;
using PulseCast.App.Validation;
using Xunit;

namespace PulseCast.App.Tests;

[Collection("PulseCastConfigFile")]
public class PreferencesSessionTests : IDisposable
{
    private const string Dummy = "session-dummy-key";
    private const string AlsoDummy = "session-dummy-also";
    private const StreamKeySlot Primary = StreamKeySlot.Primary;
    private const StreamKeySlot Also = StreamKeySlot.Also;

    public PreferencesSessionTests() => Clean();

    public void Dispose() => Clean();

    [Fact]
    public void FreshLaunch_HasReuseOff_AndStoresNothing()
    {
        var session = new PreferencesSession();
        var loaded = session.Load();
        Assert.False(loaded.Unreadable);
        Assert.False(loaded.Preferences.SaveKeyForReuse);
        Assert.False(loaded.Preferences.SaveAlsoKeyForReuse);
        Assert.Null(session.RestoreKeys(loaded).Notice);

        Assert.Null(session.KeyEdited(Primary, enabled: false, Dummy));
        Assert.False(StreamKeyStore.MayExist(Primary));
    }

    [Fact]
    public void Normalize_AppliesDefaultsAndLimits()
    {
        var prefs = new StreamPreferences
        {
            ServerUrl = " ",
            Destination = "nowhere",
            Encoder = "",
            BitrateKbps = 1,
            LocalRecordingPath = " ",
            AlsoSendTo = "nowhere",
            ReplayBufferSeconds = 0,
            StudioTransition = "fade",
            HotkeyGoLive = "",
            HotkeyTake = "Ctrl+T"
        };

        PreferencesSession.Normalize(prefs);

        Assert.Equal("rtmp://localhost/live", prefs.ServerUrl);
        Assert.Equal(OutputDestination.LocalTest, prefs.Destination);
        Assert.Equal(EncoderLabels.Windows, prefs.Encoder);
        Assert.Equal(StreamConfigValidator.MinBitrateKbps, prefs.BitrateKbps);
        Assert.Null(prefs.LocalRecordingPath);
        Assert.Equal(DualOutput.Off, prefs.AlsoSendTo);
        Assert.Equal(ReplayBuffer.DefaultSeconds, prefs.ReplayBufferSeconds);
        Assert.Equal("Fade", prefs.StudioTransition);
        Assert.Equal("F9", prefs.HotkeyGoLive);
        Assert.Equal("Ctrl+T", prefs.HotkeyTake);
        Assert.Equal(string.Empty, prefs.TlsCaFilePath);
    }

    [Fact]
    public void Normalize_MatchesChoicesIgnoringCase_AndFillsSuggestedUrl()
    {
        var prefs = new StreamPreferences
        {
            Destination = OutputDestination.RecordToThisPc.ToUpperInvariant(),
            AlsoSendTo = OutputDestination.YouTube.ToLowerInvariant()
        };

        PreferencesSession.Normalize(prefs);

        Assert.Equal(OutputDestination.RecordToThisPc, prefs.Destination);
        Assert.True(prefs.RecordLocally);
        Assert.Equal(OutputDestination.YouTube, prefs.AlsoSendTo);
        Assert.Equal(OutputDestination.SuggestedServerUrl(OutputDestination.YouTube), prefs.AlsoServerUrl);
    }

    [Fact]
    public void Reuse_RoundTripsAcrossLaunches_AndTurningOffClears()
    {
        var session = new PreferencesSession();
        Assert.True(session.TryChangeReuse(Primary, true, false, Dummy, out var notice));
        Assert.Null(notice);
        Assert.DoesNotContain(Dummy, File.ReadAllText(ConfigurationService.ConfigFilePath));

        var next = new PreferencesSession();
        var restored = next.RestoreKeys(next.Load());
        Assert.Equal(Dummy, restored.PrimaryKey);
        Assert.Null(restored.AlsoKey);
        Assert.StartsWith("Loaded preferences", restored.Notice);
        Assert.DoesNotContain(Dummy, restored.ToString());

        Assert.True(next.TryChangeReuse(Primary, false, false, Dummy, out _));
        Assert.False(StreamKeyStore.MayExist(Primary));
    }

    [Fact]
    public void ReuseOff_ClearsLeftoverKeyAtLaunch()
    {
        Assert.True(StreamKeyStore.TrySave(Primary, Dummy, out _));
        var session = new PreferencesSession();
        Assert.Null(session.RestoreKeys(session.Load()).PrimaryKey);
        Assert.False(StreamKeyStore.MayExist(Primary));
    }

    [Fact]
    public void UnreadablePreferences_KeepKeysAcrossLaunchesAndFirstRun()
    {
        Assert.True(StreamKeyStore.TrySave(Primary, Dummy, out _));
        Assert.True(StreamKeyStore.TrySave(Also, AlsoDummy, out _));
        File.WriteAllText(ConfigurationService.ConfigFilePath, "{ not-json");

        for (var launch = 0; launch < 2; launch++)
        {
            var session = new PreferencesSession();
            var loaded = session.Load();
            Assert.Equal(PreferencesSession.UnreadableNotice, loaded.Notice);
            Assert.True(loaded.Preferences.SaveKeyForReuse);
            Assert.True(loaded.Preferences.SaveAlsoKeyForReuse);

            var restored = session.RestoreKeys(loaded);
            Assert.Equal(Dummy, restored.PrimaryKey);
            Assert.Equal(AlsoDummy, restored.AlsoKey);
            Assert.Null(restored.Notice);

            Assert.False(session.TryChangeReuse(Primary, false, true, Dummy, out var notice));
            Assert.Equal(PreferencesSession.ReuseSaveFailedNotice, notice);
            Assert.True(PreferencesSession.ShouldShowFirstRun());
            Assert.Null(PreferencesSession.CompleteFirstRun());
            Assert.Equal("{ not-json", File.ReadAllText(ConfigurationService.ConfigFilePath));
        }

        Assert.True(StreamKeyStore.MayExist(Primary));
        Assert.True(StreamKeyStore.MayExist(Also));
    }

    [Fact]
    public void LockedKeyAtLaunch_SurvivesStart_UntilUserEdits()
    {
        ConfigurationService.Save(new StreamPreferences { SaveKeyForReuse = true });
        Assert.True(StreamKeyStore.TrySave(Primary, Dummy, out _));

        var session = new PreferencesSession();
        var loaded = session.Load();
        using (new FileStream(StreamKeyStore.FilePath(Primary), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var restored = session.RestoreKeys(loaded);
            Assert.Equal(string.Empty, restored.PrimaryKey);
            Assert.Contains("stays saved for the next try", restored.Notice);
        }

        Assert.Null(session.SaveForStart(new StreamConfig(), false, true, false).KeyNotice);
        Assert.Equal(Dummy, StreamKeyStore.TryLoad(Primary).Key);

        Assert.Null(session.KeyEdited(Primary, true, string.Empty));
        Assert.False(StreamKeyStore.MayExist(Primary));
    }

    [Fact]
    public void SaveForStart_WritesFlagsAndKeys()
    {
        var config = new StreamConfig { StreamKey = Dummy, AlsoStreamKey = AlsoDummy };
        var result = new PreferencesSession().SaveForStart(config, true, true, false);

        Assert.Null(result.ActivityNotice);
        var prefs = ConfigurationService.Load();
        Assert.True(prefs.AdvancedSettingsVisible);
        Assert.True(prefs.FirstRunCompleted);
        Assert.True(prefs.SaveKeyForReuse);
        Assert.False(prefs.SaveAlsoKeyForReuse);
        Assert.Equal(Dummy, StreamKeyStore.TryLoad(Primary).Key);
        Assert.False(StreamKeyStore.MayExist(Also));
    }

    [Fact]
    public void FailedSave_KeepsPreviousKey_AndStaysVisibleThroughStart()
    {
        var session = new PreferencesSession();
        Assert.True(session.TryChangeReuse(Primary, true, false, Dummy, out _));
        StreamKeyStore.Protector = new FailingProtector();
        var config = new StreamConfig { StreamKey = Dummy + "-next" };

        var result = session.SaveForStart(config, false, true, false);
        Assert.Contains("will come back next time", result.KeyNotice);
        Assert.Equal(result.KeyNotice, result.ActivityNotice);
        Assert.Equal(result.KeyNotice, PreferencesSession.KeepKeyNoticeVisible(result.KeyNotice, result.KeyNotice!));
        Assert.Equal(result.KeyNotice + " Launch", PreferencesSession.KeepKeyNoticeVisible(result.KeyNotice, "Launch"));

        // A directory where the temp file goes makes the preferences write fail.
        Directory.CreateDirectory(ConfigurationService.ConfigFilePath + ".tmp");
        var blocked = session.SaveForStart(config, false, true, false);
        Assert.Equal(PreferencesSession.StartSaveFailedNotice, blocked.ActivityNotice);
        Assert.Equal(result.KeyNotice, blocked.KeyNotice);
        Assert.Equal(PreferencesSession.FirstRunSaveFailedNotice, PreferencesSession.CompleteFirstRun());
        Assert.Equal(Dummy, StreamKeyStore.TryLoad(Primary).Key);
    }

    private static void Clean()
    {
        StreamKeyStore.ResetForTests();
        var path = ConfigurationService.ConfigFilePath;
        File.Delete(path);
        if (Directory.Exists(path + ".tmp"))
        {
            Directory.Delete(path + ".tmp");
        }

        File.Delete(path + ".tmp");
    }

    private sealed class FailingProtector : ISecretProtector
    {
        public byte[] Protect(byte[] plaintext) => throw new InvalidOperationException("protect failed");

        public byte[] Unprotect(byte[] protectedBytes) => new WindowsDpapiSecretProtector().Unprotect(protectedBytes);
    }
}
