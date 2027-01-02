using System.Diagnostics;
using System.Drawing;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using PulseCast.App.Services;
using PulseCast.App.Tests.Fakes;
using Velopack.Locators;
using Velopack.Sources;
using Xunit;

namespace PulseCast.App.Tests;

public sealed class QuietUpdaterTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("pc-update-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    internal sealed class FakeSource : IAppUpdateSource
    {
        public bool IsSupported { get; set; } = true;
        public string? PendingVersion { get; set; }
        public string? Available { get; set; } = "1.0.1";
        public Exception? Failure { get; set; }
        public int Checks;
        public List<bool> Applied { get; } = [];

        public Task<string?> DownloadNewerAsync(CancellationToken cancellationToken)
        {
            Checks++;
            if (Failure is not null) throw Failure;
            PendingVersion = Available ?? PendingVersion;
            return Task.FromResult(Available);
        }

        public void ApplyAfterExit(bool restart) => Applied.Add(restart);
    }

    private QuietUpdater Create(FakeSource source, bool otherInstance = false) => new(source, _dir, () => otherInstance);

    [Fact]
    public async Task IdleClose_AppliesWithoutRestart_AfterOneCheck()
    {
        var source = new FakeSource();
        var updater = Create(source);
        await updater.CheckOnceAsync();
        await updater.CheckOnceAsync();
        Assert.Equal(1, source.Checks);
        Assert.Equal(QuietUpdater.ReadyStatus, updater.StatusFor(false));
        Assert.Empty(source.Applied);

        updater.NoteCloseRequested(false);
        Assert.True(updater.TryApplyAtExit(false));
        Assert.Equal([false], source.Applied);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task BusySession_HidesStatusAndDefersUpdate(bool busyAtRequest, bool busyAtExit)
    {
        var source = new FakeSource();
        var updater = Create(source);
        await updater.CheckOnceAsync();
        Assert.Null(updater.StatusFor(true));

        updater.NoteCloseRequested(busyAtRequest);
        updater.NoteCloseRequested(false); // the second close after stopping must not clear it
        Assert.False(updater.TryApplyAtExit(busyAtExit));
        Assert.Empty(source.Applied);

        Assert.True(Create(source).TryApplyAtStartup());
        Assert.Equal([true], source.Applied);
        // Still pending on the following launch means it failed; do not loop.
        Assert.False(Create(source).TryApplyAtStartup());
    }

    [Fact]
    public async Task ExitWithoutCloseRequest_OrWithAnotherInstance_DoesNotApply()
    {
        var source = new FakeSource();
        var crashed = Create(source);
        await crashed.CheckOnceAsync();
        Assert.False(crashed.TryApplyAtExit(false));

        var second = Create(source, otherInstance: true);
        Assert.False(second.TryApplyAtStartup());
        await second.CheckOnceAsync();
        second.NoteCloseRequested(false);
        Assert.False(second.TryApplyAtExit(false));
        Assert.Empty(source.Applied);
    }

    [Fact]
    public async Task FailedCheck_IsSilentAndLoggedWithoutDetails()
    {
        var updater = Create(new FakeSource { Failure = new HttpRequestException("https://example.test/secret") });
        await updater.CheckOnceAsync();
        Assert.Null(updater.StatusFor(false));
        var log = File.ReadAllText(Path.Combine(_dir, QuietUpdater.LogFileName));
        Assert.Contains(nameof(HttpRequestException), log);
        Assert.DoesNotContain("example.test", log);
    }

    [Fact]
    public void DevBuild_HasNoUpdater() => Assert.Null(VelopackUpdateSource.CreateForInstalledApp());

    [Fact]
    public void Downloader_RejectsPlainHttp()
    {
        var downloader = new HttpsOnlyDownloader(new HttpClientFileDownloader());
        Assert.Throws<InvalidOperationException>(() => { _ = downloader.DownloadString("http://example.test/feed"); });
        Assert.Throws<InvalidOperationException>(() => { _ = downloader.DownloadBytes("http://example.test/feed"); });
        Assert.Throws<InvalidOperationException>(() => { _ = downloader.DownloadFile("http://example.test/a", "a", _ => { }); });
        Assert.Equal("https://github.com/bosswinner3000-wq/pulsecast-releases", VelopackUpdateSource.FeedUrl);
    }

    [Fact]
    public async Task Velopack_DownloadsNextVersion_AndRejectsTamperedPackage()
    {
        var feed = MakeFeed(tamper: false);
        var source = MakeSource(feed);
        Assert.Null(source.PendingVersion);
        Assert.Equal("1.0.1", await source.DownloadNewerAsync(CancellationToken.None));
        Assert.Equal("1.0.1", MakeSource(feed).PendingVersion);

        File.AppendAllText(Path.Combine(_dir, "packages", PackageName), "x");
        Assert.Null(source.PendingVersion);
    }

    [Fact]
    public async Task Velopack_RejectsPackageThatDoesNotMatchFeed()
    {
        var source = MakeSource(MakeFeed(tamper: true));
        await Assert.ThrowsAnyAsync<Exception>(() => source.DownloadNewerAsync(CancellationToken.None));
        Assert.Null(source.PendingVersion);
    }

    private const string PackageName = "PulseCastApp-1.0.1-full.nupkg";

    private VelopackUpdateSource MakeSource(string feed) => new(
        new SimpleFileSource(new DirectoryInfo(feed)),
        new TestVelopackLocator("PulseCastApp", "1.0.0", Directory.CreateDirectory(Path.Combine(_dir, "packages")).FullName),
        _dir);

    private string MakeFeed(bool tamper)
    {
        var feed = Directory.CreateDirectory(Path.Combine(_dir, "feed")).FullName;
        var package = Path.Combine(feed, PackageName);
        using (var zip = ZipFile.Open(package, ZipArchiveMode.Create))
        {
            void Add(string name, string text)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write(text);
            }

            Add("PulseCastApp.nuspec", """
                <?xml version="1.0" encoding="utf-8"?>
                <package xmlns="http://schemas.microsoft.com/packaging/2010/07/nuspec.xsd"><metadata>
                <id>PulseCastApp</id><version>1.0.1</version><title>PulseCast</title><authors>PulseCast</authors>
                <description>PulseCast</description><channel>win</channel><mainExe>PulseCast.Studio.exe</mainExe><os>win</os><rid>win-x64</rid>
                </metadata></package>
                """);
            Add("lib/app/pulsecast.installed", "1.0.1");
        }

        var bytes = File.ReadAllBytes(package);
        var sha256 = tamper ? new string('A', 64) : Convert.ToHexString(SHA256.HashData(bytes));
        File.WriteAllText(Path.Combine(feed, "releases.win.json"), JsonSerializer.Serialize(new
        {
            Assets = new[]
            {
                new
                {
                    PackageId = "PulseCastApp", Version = "1.0.1", Type = "Full", FileName = PackageName,
                    SHA1 = Convert.ToHexString(SHA1.HashData(bytes)), SHA256 = sha256, Size = bytes.Length
                }
            }
        }));
        return feed;
    }
}
