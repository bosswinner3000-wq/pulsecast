using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using PulseCast.App.Services;
using PulseCast.App.Tests.Fakes;
using Velopack.Locators;
using Velopack.Sources;
using Xunit;

namespace PulseCast.App.Tests;

[Collection("PulseCastConfigFile")]
public sealed class AppUpkeepFixTests : IDisposable
{
    private const string Dummy = "upkeep-dummy-key";
    private readonly string _dir = Directory.CreateTempSubdirectory("pc-upkeep-").FullName;
    private readonly string _previousData = AppDataPaths.DataDirectory;
    private readonly string _data;
    private readonly UpdateRollbackStore _store;

    public AppUpkeepFixTests()
    {
        _data = Directory.CreateDirectory(Path.Combine(_dir, "data")).FullName;
        _store = new UpdateRollbackStore(Path.Combine(_dir, "updates"), _data);
        AppDataPaths.UseDirectoryForTests(_data);
        StreamKeyStore.StorageDirectory = _data;
    }

    public void Dispose()
    {
        StreamKeyStore.ResetForTests();
        AppDataPaths.UseDirectoryForTests(_previousData);
        Directory.Delete(_dir, recursive: true);
    }

    // A mutex belongs to one thread, so each simulated copy of the app gets its own.
    private static T OnOtherThread<T>(Func<T> body)
    {
        var result = default(T)!;
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { result = body(); }
            catch (Exception ex) { failure = ex; }
        });
        thread.Start();
        thread.Join();
        if (failure is not null) throw new InvalidOperationException("Other copy failed.", failure);
        return result;
    }

    private static bool CanStart(string directory, TimeSpan wait = default) => OnOtherThread(() =>
    {
        using var instance = SingleInstance.TryAcquire(directory, wait);
        return instance is not null;
    });

    [Fact]
    public void SecondCopy_CannotDeleteTheKeyTheFirstCopySaved()
    {
        var stale = new PreferencesSession();
        var staleReuse = stale.Load().Preferences.SaveKeyForReuse;
        using var first = SingleInstance.TryAcquire(_data, TimeSpan.Zero);
        Assert.NotNull(first);
        Assert.True(new PreferencesSession().TryChangeReuse(StreamKeySlot.Primary, true, false, Dummy, out _));

        OnOtherThread(() =>
        {
            using var second = SingleInstance.TryAcquire(_data.ToUpperInvariant() + "\\", TimeSpan.Zero);
            if (second is not null) stale.SaveForStart(MockHardwareHarness.SyntheticConfig(), false, staleReuse, false);
            return true;
        });

        Assert.Equal(Dummy, StreamKeyStore.TryLoad(StreamKeySlot.Primary).Key);
    }

    [Fact]
    public void SingleInstance_AllowsOtherFoldersAndTheNextLaunch()
    {
        using (var first = SingleInstance.TryAcquire(_data, TimeSpan.Zero))
        {
            Assert.NotNull(first);
            Assert.False(CanStart(_data));
            Assert.True(CanStart(Path.Combine(_dir, "elsewhere")));
        }

        Assert.True(CanStart(_data));
    }

    [Fact]
    public void SingleInstance_WaitsForACopyThatIsClosing()
    {
        using var held = new ManualResetEventSlim();
        var closing = new Thread(() =>
        {
            using var instance = SingleInstance.TryAcquire(_data, TimeSpan.Zero);
            held.Set();
            Thread.Sleep(300);
        });
        closing.Start();
        held.Wait();
        using var next = SingleInstance.TryAcquire(_data, TimeSpan.FromSeconds(10));
        closing.Join();
        Assert.NotNull(next);
    }

    [Fact]
    public void SingleInstance_RecoversAfterACrash()
    {
        SingleInstance? leaked = null;
        OnOtherThread(() => leaked = SingleInstance.TryAcquire(_data, TimeSpan.Zero));
        Assert.NotNull(leaked);
        using var next = SingleInstance.TryAcquire(_data, TimeSpan.Zero);
        Assert.NotNull(next);
        GC.KeepAlive(leaked);
    }

    [Fact]
    public void SingleInstance_UsesTheFolderSettingsLiveIn()
    {
        var app = Directory.CreateDirectory(Path.Combine(_dir, "app")).FullName;
        Assert.Equal(app, SingleInstance.DataDirectoryFor(app, _dir));
        File.WriteAllText(Path.Combine(app, AppDataPaths.InstalledMarkerFileName), "1.0.0");
        Assert.Equal(AppDataPaths.InstalledDataDirectory(_dir), SingleInstance.DataDirectoryFor(app, _dir));
        Assert.False(Directory.Exists(AppDataPaths.InstalledDataDirectory(_dir)));
    }

    private string MakePackage(string version = "1.0.1")
    {
        var feed = Directory.CreateDirectory(Path.Combine(_dir, "feed")).FullName;
        var package = Path.Combine(feed, $"PulseCastApp-{version}-full.nupkg");
        using var zip = ZipFile.Open(package, ZipArchiveMode.Create);
        void Add(string name, string text)
        {
            using var writer = new StreamWriter(zip.CreateEntry(name).Open());
            writer.Write(text);
        }

        Add("PulseCastApp.nuspec", $"""
            <?xml version="1.0" encoding="utf-8"?>
            <package xmlns="http://schemas.microsoft.com/packaging/2010/07/nuspec.xsd"><metadata>
            <id>PulseCastApp</id><version>{version}</version><title>PulseCast</title><authors>PulseCast</authors>
            <description>PulseCast</description><channel>win</channel><mainExe>PulseCast.Studio.exe</mainExe><os>win</os><rid>win-x64</rid>
            </metadata></package>
            """);
        Add("lib/app/pulsecast.installed", version);
        Add("lib/app/PulseCast.Studio.exe", "exe");
        return package;
    }

    private Task<StagedCheckOutcome> Check(string package, int exitCode, string version = "1.0.1") =>
        StagedUpdateCheck.RunAsync(package, version, _store.StagingDirectory, _data, default,
            (_, _, _) => Task.FromResult(exitCode));

    [Fact]
    public async Task UnexpectedCheckExit_IsRetriedOnTheNextLaunch()
    {
        var package = MakePackage();
        var bytes = File.ReadAllBytes(package);
        var feed = Path.GetDirectoryName(package)!;
        File.WriteAllText(Path.Combine(feed, "releases.win.json"), JsonSerializer.Serialize(new
        {
            Assets = new[]
            {
                new
                {
                    PackageId = "PulseCastApp", Version = "1.0.1", Type = "Full", FileName = Path.GetFileName(package),
                    SHA1 = Convert.ToHexString(SHA1.HashData(bytes)), SHA256 = Convert.ToHexString(SHA256.HashData(bytes)),
                    Size = bytes.Length
                }
            }
        }));
        var packages = Directory.CreateDirectory(Path.Combine(_dir, "packages")).FullName;
        VelopackUpdateSource Launch(int exitCode) => new(
            new SimpleFileSource(new DirectoryInfo(feed)),
            new TestVelopackLocator("PulseCastApp", "1.0.0", packages),
            _dir, _store, (_, _, _) => Task.FromResult(exitCode));

        var unlucky = Launch(1);
        await Assert.ThrowsAnyAsync<Exception>(() => unlucky.DownloadNewerAsync(default));
        Assert.Null(_store.SkippedVersion);
        Assert.Null(unlucky.PendingVersion);

        Assert.Equal("1.0.1", await Launch(StagedUpdateCheck.PassedExitCode).DownloadNewerAsync(default));
    }

    [Fact]
    public async Task UnexpectedCheckExit_IsRefusedAfterRepeatedFailures()
    {
        var package = MakePackage();
        for (var i = 1; i < StagedUpdateCheck.MaxFailedAttempts; i++)
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => Check(package, 1));
        }

        Assert.Equal(StagedCheckOutcome.Refused, await Check(package, 1));
        Assert.Equal(StagedCheckOutcome.Refused, await Check(MakePackage("1.0.2"), StagedUpdateCheck.RefusedExitCode, "1.0.2"));
    }

    [Fact]
    public async Task FailedCheckCount_StartsOverForANewVersionAndAfterAPass()
    {
        var package = MakePackage();
        var newer = MakePackage("1.0.2");
        async Task FailShortOfLimit(string file, string version)
        {
            for (var i = 1; i < StagedUpdateCheck.MaxFailedAttempts; i++)
            {
                await Assert.ThrowsAsync<InvalidOperationException>(() => Check(file, 1, version));
            }
        }

        await FailShortOfLimit(package, "1.0.1");
        await FailShortOfLimit(newer, "1.0.2");
        Assert.Equal(StagedCheckOutcome.Passed, await Check(newer, 0, "1.0.2"));
        await FailShortOfLimit(newer, "1.0.2");
    }

    [Fact]
    public async Task CheckEndedByClosing_DoesNotCount()
    {
        var package = MakePackage();
        for (var i = 0; i <= StagedUpdateCheck.MaxFailedAttempts; i++)
        {
            using var closing = new CancellationTokenSource();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => StagedUpdateCheck.RunAsync(
                package, "1.0.1", _store.StagingDirectory, _data, closing.Token,
                (_, _, _) => { closing.Cancel(); return Task.FromResult(1); }));
        }
    }

    [Theory]
    [InlineData(10, 60)]
    [InlineData(30, 60)]
    [InlineData(120, 240)]
    [InlineData(300, 600)]
    [InlineData(5000, 600)]
    public void ReplaySaveLimit_GrowsWithClipLength(int clipSeconds, int limitSeconds)
    {
        var budgets = new List<TimeSpan>();
        var muxer = new FfmpegReplayMp4Muxer
        {
            BudgetForTests = budgets.Add,
            RunForTests = _ => null
        };
        ReplayJpegFrame[] frames = [new([1], TimeSpan.FromSeconds(clipSeconds), 640, 360)];
        Assert.True(muxer.TryMux(frames, Path.Combine(_dir, "clip.mp4"), out _));
        Assert.Equal([TimeSpan.FromSeconds(limitSeconds)], budgets);
    }

    [Theory]
    [InlineData("CON.mp4")]
    [InlineData("nul")]
    [InlineData("com1.mp4")]
    [InlineData("CON.tar.mp4")]
    [InlineData("CON .mp4")]
    [InlineData("sub/AUX.mp4")]
    public void ReservedReplayNames_AreRejectedAsReserved(string name)
    {
        using var buffer = new ReplayBuffer { SaveDirectoryOverride = _dir };
        Assert.False(buffer.TryResolveSavePath(name, out _, out var error));
        Assert.Contains("reserved", error);
        Assert.True(buffer.TryResolveSavePath("console.mp4", out _, out _));
        Assert.False(buffer.TryResolveSavePath("../CON.mp4", out _, out error));
        Assert.Contains("parent-directory", error);
    }
}
