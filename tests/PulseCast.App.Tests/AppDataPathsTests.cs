using PulseCast.App.Services;
using Xunit;

namespace PulseCast.App.Tests;

public class AppDataPathsTests : IDisposable
{
    private const string Config = AppDataPaths.ConfigFileName;
    private static readonly string Key = StreamKeyStore.FileName(StreamKeySlot.Primary);
    private static readonly string AlsoKey = StreamKeyStore.FileName(StreamKeySlot.Also);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "pulsecast-data-" + Guid.NewGuid().ToString("N"));
    private readonly string _app;
    private readonly string _data;

    public AppDataPathsTests()
    {
        _app = Path.Combine(_root, "app");
        _data = AppDataPaths.InstalledDataDirectory(Path.Combine(_root, "local"));
        Directory.CreateDirectory(_app);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    private void MarkInstalled() => File.WriteAllText(Path.Combine(_app, AppDataPaths.InstalledMarkerFileName), "");

    private string Legacy(string name, string content)
    {
        var path = Path.Combine(_app, name);
        File.WriteAllText(path, content);
        return path;
    }

    private string Migrated(string name) => File.ReadAllText(Path.Combine(_data, name));

    [Fact]
    public void WithoutMarker_KeepsDataBesideExecutable()
    {
        Assert.Equal(_app, AppDataPaths.Resolve(_app, _data));
        Assert.False(Directory.Exists(_data));
        Assert.Equal(AppContext.BaseDirectory, AppDataPaths.DataDirectory);
    }

    [Fact]
    public void FreshInstall_CreatesEmptyDataFolder()
    {
        MarkInstalled();
        Assert.Equal(_data, AppDataPaths.Resolve(_app, _data));
        Assert.Empty(Directory.GetFiles(_data));
    }

    [Fact]
    public void Migration_CopiesSettingsAndKeys_AndKeepsOriginals()
    {
        MarkInstalled();
        var original = Legacy(Config, "{\"BitrateKbps\":4000}");
        Legacy(Key, "dummy-cipher-1");
        Legacy(AlsoKey, "dummy-cipher-2");

        Assert.Equal(_data, AppDataPaths.Resolve(_app, _data));

        Assert.Equal("{\"BitrateKbps\":4000}", Migrated(Config));
        Assert.Equal("dummy-cipher-1", Migrated(Key));
        Assert.Equal("dummy-cipher-2", Migrated(AlsoKey));
        Assert.True(File.Exists(original));
        Assert.True(File.Exists(Path.Combine(_app, Key)));
    }

    [Fact]
    public void Migration_PreservesUnreadableConfig()
    {
        MarkInstalled();
        Legacy(Config, "{ not-json");
        Legacy(Key, "dummy-cipher");

        AppDataPaths.Resolve(_app, _data);

        Assert.Equal("{ not-json", Migrated(Config));
        Assert.Equal("dummy-cipher", Migrated(Key));
    }

    [Fact]
    public void LaterLaunch_DoesNotOverwriteOrRestoreDeletedKey()
    {
        MarkInstalled();
        Legacy(Config, "{\"old\":true}");
        Legacy(Key, "dummy-cipher");
        AppDataPaths.Resolve(_app, _data);
        File.WriteAllText(Path.Combine(_data, Config), "{\"new\":true}");
        File.Delete(Path.Combine(_data, Key));

        Assert.Equal(_data, AppDataPaths.Resolve(_app, _data));

        Assert.Equal("{\"new\":true}", Migrated(Config));
        Assert.False(File.Exists(Path.Combine(_data, Key)));
    }

    [Fact]
    public void FailedCopy_FallsBackWithoutPartialData_AndRetriesNextLaunch()
    {
        MarkInstalled();
        Legacy(Config, "{}");
        var key = Legacy(Key, "dummy-cipher");

        using (new FileStream(key, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Equal(_app, AppDataPaths.Resolve(_app, _data));
        }

        Assert.False(Directory.Exists(_data));
        Assert.Empty(Directory.GetDirectories(Path.GetDirectoryName(_data)!));

        Assert.Equal(_data, AppDataPaths.Resolve(_app, _data));
        Assert.Equal("dummy-cipher", Migrated(Key));
    }
}
