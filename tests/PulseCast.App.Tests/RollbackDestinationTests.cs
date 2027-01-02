using PulseCast.App.Services;
using Xunit;

namespace PulseCast.App.Tests;

[Collection("PulseCastConfigFile")]
public sealed class RollbackDestinationTests : IDisposable
{
    private const string Before = """{"Destination":"Twitch","Platform":"Twitch","ServerUrl":"rtmps://ingest.global-contribute.live-video.net/app","AlsoSendTo":"Twitch","AlsoServerUrl":"rtmps://ingest.global-contribute.live-video.net/app","BitrateKbps":3000,"SaveKeyForReuse":true,"SaveAlsoKeyForReuse":true}""";
    private const string After = """{"Destination":"YouTube","Platform":"YouTube","ServerUrl":"rtmps://a.rtmps.youtube.com/live2","AlsoSendTo":"YouTube","AlsoServerUrl":"rtmps://a.rtmps.youtube.com/live2","BitrateKbps":5000,"SaveKeyForReuse":true,"SaveAlsoKeyForReuse":true}""";

    private readonly string _dir = Directory.CreateTempSubdirectory("pc-rollback-").FullName;
    private readonly string _data;
    private readonly UpdateRollbackStore _store;

    public RollbackDestinationTests()
    {
        _data = Directory.CreateDirectory(Path.Combine(_dir, "data")).FullName;
        _store = new UpdateRollbackStore(Path.Combine(_dir, "updates"), _data);
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Config => Path.Combine(_data, "pulsecast.json");
    private string KeyFile(StreamKeySlot slot) => Path.Combine(_data, StreamKeyStore.FileName(slot));

    private void RollBack(string? before, params StreamKeySlot[] keys)
    {
        var package = Path.Combine(_dir, "old.nupkg");
        File.WriteAllText(package, "old");
        if (before is not null) File.WriteAllText(Config, before);
        _store.Prepare("1.0.0", "1.1.0", package);
        File.WriteAllText(Config, After);
        foreach (var slot in keys) File.WriteAllBytes(KeyFile(slot), [1, 2, 3]);
        _store.MarkRequested(_store.Read()!, true);
        Assert.Null(_store.Reconcile("1.0.0"));
        foreach (var slot in keys) Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(KeyFile(slot)));
    }

    [Fact]
    public void Rollback_KeepsTheCurrentDestinationForSavedKeys()
    {
        RollBack(Before, StreamKeySlot.Primary, StreamKeySlot.Also);
        Assert.True(ConfigurationService.TryLoad(Config, out var prefs));
        Assert.Equal(3000, prefs.BitrateKbps);
        Assert.Equal(OutputDestination.YouTube, prefs.Destination);
        Assert.Equal(StreamingPlatform.YouTube, prefs.Platform);
        Assert.Equal("rtmps://a.rtmps.youtube.com/live2", prefs.ServerUrl);
        Assert.Equal(OutputDestination.YouTube, prefs.AlsoSendTo);
        Assert.Equal("rtmps://a.rtmps.youtube.com/live2", prefs.AlsoServerUrl);
    }

    [Fact]
    public void Rollback_WithoutEarlierSettings_KeepsTheKeysDestination()
    {
        RollBack(null, StreamKeySlot.Primary);
        Assert.True(ConfigurationService.TryLoad(Config, out var prefs));
        Assert.True(prefs.SaveKeyForReuse);
        Assert.Equal(OutputDestination.YouTube, prefs.Destination);
        Assert.Equal("rtmps://a.rtmps.youtube.com/live2", prefs.ServerUrl);
    }

    [Theory]
    [InlineData(Before)]
    [InlineData(null)]
    public void RollbackRequest_PreparesTheSnapshotForEarlierVersions(string? before)
    {
        var package = Path.Combine(_dir, "old.nupkg");
        File.WriteAllText(package, "old");
        if (before is not null) File.WriteAllText(Config, before);
        _store.Prepare("1.0.0", "1.1.0", package);
        File.WriteAllText(Config, After);
        File.WriteAllBytes(KeyFile(StreamKeySlot.Primary), [1, 2, 3]);
        _store.KeepKeyDestinationsForRollback();
        Assert.True(ConfigurationService.TryLoad(Path.Combine(_dir, "updates", "rollback", "settings", "pulsecast.json"), out var prefs));
        Assert.Equal(OutputDestination.YouTube, prefs.Destination);
        Assert.Equal(After, File.ReadAllText(Config));
    }

    [Fact]
    public void Rollback_LeavesSettingsUntouchedWhenTheDestinationMatches()
    {
        const string legacy = """{"FirstRunCompleted":true,"SaveKeyForReuse":true,"BitrateKbps":4321}""";
        var package = Path.Combine(_dir, "old.nupkg");
        File.WriteAllText(package, "old");
        File.WriteAllText(Config, legacy);
        File.WriteAllBytes(KeyFile(StreamKeySlot.Primary), [1, 2, 3]);
        _store.Prepare("1.0.0", "1.1.0", package);
        File.WriteAllText(Config, """{"FirstRunCompleted":true,"SaveKeyForReuse":true,"BitrateKbps":2345}""");
        _store.KeepKeyDestinationsForRollback();
        _store.MarkRequested(_store.Read()!, true);
        _store.Reconcile("1.0.0");
        Assert.Equal(legacy, File.ReadAllText(Config));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Rollback_WithUnknownOwnership_LeavesNoServer(bool atRequest)
    {
        var package = Path.Combine(_dir, "old.nupkg");
        File.WriteAllText(package, "old");
        File.WriteAllText(Config, Before);
        _store.Prepare("1.0.0", "1.1.0", package);
        File.WriteAllText(Config, After);
        File.WriteAllBytes(KeyFile(StreamKeySlot.Primary), [1, 2, 3]);
        File.WriteAllText(Path.Combine(_data, StreamKeyBinding.FileName(StreamKeySlot.Primary)), "garbage");

        var result = Config;
        if (atRequest)
        {
            _store.KeepKeyDestinationsForRollback();
            result = Path.Combine(_dir, "updates", "rollback", "settings", "pulsecast.json");
        }
        else
        {
            _store.MarkRequested(_store.Read()!, true);
            _store.Reconcile("1.0.0");
        }

        Assert.True(ConfigurationService.TryLoad(result, out var prefs));
        PreferencesSession.Normalize(prefs);
        Assert.Equal(OutputDestination.CustomRtmp, prefs.Destination);
        Assert.Equal(string.Empty, prefs.ServerUrl);
        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(KeyFile(StreamKeySlot.Primary)));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Rollback_KeepsInactiveOutputsInactive(bool damaged, bool atRequest)
    {
        var package = Path.Combine(_dir, "old.nupkg");
        File.WriteAllText(package, "old");
        File.WriteAllText(Config, Before);
        _store.Prepare("1.0.0", "1.1.0", package);
        File.WriteAllText(Config, Before.Replace("\"Destination\":\"Twitch\"", "\"Destination\":\"Record to this PC\"")
            .Replace("\"AlsoSendTo\":\"Twitch\"", "\"AlsoSendTo\":\"Off\""));
        foreach (var slot in new[] { StreamKeySlot.Primary, StreamKeySlot.Also })
        {
            File.WriteAllBytes(KeyFile(slot), [1, 2, 3]);
            var binding = $$"""[{"Ciphertext":"{{StreamKeyBinding.Hash([1, 2, 3])}}","Destination":"YouTube","ServerUrl":"rtmps://a.rtmps.youtube.com/live2"}]""";
            File.WriteAllText(Path.Combine(_data, StreamKeyBinding.FileName(slot)), damaged ? "garbage" : binding);
        }

        var result = Config;
        if (atRequest)
        {
            _store.KeepKeyDestinationsForRollback();
            result = Path.Combine(_dir, "updates", "rollback", "settings", "pulsecast.json");
        }
        else
        {
            _store.MarkRequested(_store.Read()!, true);
            _store.Reconcile("1.0.0");
        }

        Assert.True(ConfigurationService.TryLoad(result, out var prefs));
        Assert.Equal(OutputDestination.RecordToThisPc, prefs.Destination);
        Assert.Equal(DualOutput.Off, prefs.AlsoSendTo);
        var address = damaged ? string.Empty : "rtmps://a.rtmps.youtube.com/live2";
        Assert.Equal(address, prefs.ServerUrl);
        Assert.Equal(address, prefs.AlsoServerUrl);
    }

    [Fact]
    public void Rollback_RestoresTheOldDestinationWhereNoKeyIsSaved()
    {
        RollBack(Before, StreamKeySlot.Also);
        Assert.True(ConfigurationService.TryLoad(Config, out var prefs));
        Assert.Equal(OutputDestination.Twitch, prefs.Destination);
        Assert.Equal(OutputDestination.YouTube, prefs.AlsoSendTo);
    }
}
