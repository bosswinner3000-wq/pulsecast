using System.Diagnostics;
using System.Drawing;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Forms;
using PulseCast.App.Models;
using PulseCast.App.Services;
using PulseCast.App.Tests.Fakes;
using PulseCast.App.UI;
using Velopack.Locators;
using Velopack.Sources;
using Xunit;

namespace PulseCast.App.Tests;

// Kept out of the parallel tests, whose timing checks are sensitive to extra load.
[Collection("PulseCastConfigFile")]
public sealed class UpdateSafetyTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("pc-safety-").FullName;
    private readonly string _data;
    private readonly UpdateRollbackStore _store;

    public UpdateSafetyTests()
    {
        _data = Directory.CreateDirectory(Path.Combine(_dir, "data")).FullName;
        _store = new UpdateRollbackStore(Path.Combine(_dir, "updates"), _data);
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Config => Path.Combine(_data, "pulsecast.json");
    private string KeyFile => Path.Combine(_data, StreamKeyStore.FileName(StreamKeySlot.Primary));

    internal sealed class FakeRollback : IUpdateRollbackSource
    {
        public string? Previous = "1.0.0";
        public int Rollbacks;
        public bool Discarded;
        public string? ReconcileRollback() => RestorePending ? throw new IOException() : Previous;
        public void RollbackAfterExit() => Rollbacks++;
        public void DiscardRollback() => Discarded = true;
        public bool Broken;
        public bool RestorePending { get; set; }
        public void ValidateRollback() { if (Broken) throw new InvalidDataException(); }
    }

    private QuietUpdater Updater(QuietUpdaterTests.FakeSource source, FakeRollback rollback, bool other = false)
    {
        var updater = new QuietUpdater(source, _dir, () => other, rollback);
        updater.BeginLaunch();
        return updater;
    }

    [Fact]
    public async Task Rollback_WinsOverPendingUpdate_AndWaitsForIdle()
    {
        var source = new QuietUpdaterTests.FakeSource();
        var rollback = new FakeRollback();
        var updater = Updater(source, rollback);
        await updater.CheckOnceAsync();
        Assert.Contains("1.0.0", updater.StatusFor(false));
        Assert.False(updater.CanRollback(true));
        Assert.False(updater.RequestRollback(true));

        Assert.True(updater.RequestRollback(false));
        updater.NoteCloseRequested(false);
        Assert.True(updater.TryApplyAtExit(false));
        Assert.Equal(1, rollback.Rollbacks);
        Assert.Empty(source.Applied);
    }

    [Fact]
    public async Task CleanSession_DropsRollback_AndShowsCheckedUpdate()
    {
        var rollback = new FakeRollback();
        var updater = Updater(new QuietUpdaterTests.FakeSource(), rollback);
        await updater.CheckOnceAsync();
        updater.NoteCleanSession();
        Assert.True(rollback.Discarded);
        Assert.False(updater.CanRollback(false));
        Assert.Equal(QuietUpdater.CheckedStatus, updater.StatusFor(false));
        Assert.Equal(3, updater.PassedChecks.Count);
    }

    [Fact]
    public async Task SafeMode_PausesUpdates_ButKeepsRollback()
    {
        var source = new QuietUpdaterTests.FakeSource { PendingVersion = "1.0.1" };
        var rollback = new FakeRollback();
        var updater = Updater(source, rollback);
        updater.PauseUpdates();
        Assert.False(updater.TryApplyAtStartup());
        await updater.CheckOnceAsync();
        updater.NoteCleanSession();
        Assert.Equal(0, source.Checks);
        Assert.True(updater.CanRollback(false));
        Assert.StartsWith(SafeMode.Status, updater.StatusFor(false));
        updater.NoteCloseRequested(false);
        Assert.False(updater.TryApplyAtExit(false));
    }

    [Fact]
    public void Rollback_IsRefusedWhileAnotherCopyRuns()
    {
        var other = false;
        var updater = new QuietUpdater(new QuietUpdaterTests.FakeSource(), _dir, () => other, new FakeRollback());
        updater.BeginLaunch();
        other = true;
        Assert.False(updater.RequestRollback(false));
        Assert.Equal(QuietUpdater.RollbackFailedStatus, updater.StatusFor(false));
    }

    [Fact]
    public void RollbackFailures_AreReported()
    {
        var updater = Updater(new QuietUpdaterTests.FakeSource(), new FakeRollback { Broken = true });
        Assert.False(updater.RequestRollback(false));
        Assert.Equal(QuietUpdater.RollbackFailedStatus, updater.StatusFor(false));

        var source = new QuietUpdaterTests.FakeSource { PendingVersion = "1.0.1" };
        var restoring = Updater(source, new FakeRollback { RestorePending = true });
        Assert.True(restoring.RestoreFailed);
        Assert.True(Updater(source, new FakeRollback { RestorePending = true }, other: true).RestoreFailed);
        Assert.StartsWith(QuietUpdater.RestoreFailedStatus, restoring.StatusFor(false));
        Assert.False(restoring.TryApplyAtStartup());
    }

    private string FakePackage()
    {
        var path = Path.Combine(_dir, "old.nupkg");
        File.WriteAllText(path, "old");
        return path;
    }

    [Fact]
    public void Store_RestoresSettingsOnlyAfterTheEarlierVersionStarts()
    {
        File.WriteAllText(Config, """{"BitrateKbps":3000}""");
        File.WriteAllText(Path.Combine(_data, AppDataPaths.LayoutsFileName), "[1]");
        _store.Prepare("1.0.0", "1.1.0", FakePackage());
        File.WriteAllText(Config, """{"BitrateKbps":5000}""");
        File.WriteAllText(Path.Combine(_data, AppDataPaths.LayoutsFileName), "[2]");

        _store.MarkRequested(_store.Reconcile("1.1.0")!, true);
        // The downgrade failed, so the new version keeps its settings.
        var record = _store.Reconcile("1.1.0")!;
        Assert.False(record.Requested);
        Assert.Contains("5000", File.ReadAllText(Config));

        _store.MarkRequested(record, true);
        Assert.Null(_store.Reconcile("1.0.0"));
        Assert.Equal("""{"BitrateKbps":3000}""", File.ReadAllText(Config));
        Assert.Equal("[1]", File.ReadAllText(Path.Combine(_data, AppDataPaths.LayoutsFileName)));
        Assert.Equal("1.1.0", _store.SkippedVersion);
        Assert.Null(_store.Read());
    }

    [Fact]
    public void Store_RemovesLayoutFirstSavedAfterTheUpdate()
    {
        var layouts = Path.Combine(_data, AppDataPaths.LayoutsFileName);
        _store.Prepare("1.0.0", "1.1.0", FakePackage());
        File.WriteAllText(layouts, "{}");
        _store.MarkRequested(_store.Read()!, true);
        _store.Reconcile("1.0.0");
        Assert.False(File.Exists(layouts));
    }

    [Fact]
    public void Store_KeepsLastGoodVersionAcrossUnprovenUpdates()
    {
        _store.Prepare("1.0.0", "1.1.0", FakePackage());
        _store.Prepare("1.1.0", "1.2.0", FakePackage());
        Assert.Equal("1.0.0", _store.Reconcile("1.1.0")!.From); // the chained update did not apply
        _store.Prepare("1.1.0", "1.2.0", FakePackage());
        Assert.Equal("1.0.0", _store.Reconcile("1.2.0")!.From);
        Assert.Null(_store.Reconcile("9.0.0"));
        Assert.Null(_store.Read());
    }

    [Theory]
    [InlineData("""{"SaveKeyForReuse":false}""", """{"SaveKeyForReuse":true}""", true, true)]
    [InlineData(null, """{"SaveKeyForReuse":true}""", true, true)]
    [InlineData("""{"SaveKeyForReuse":true}""", """{"SaveKeyForReuse":false}""", false, false)]
    [InlineData("""{"SaveKeyForReuse":true}""", """{"SaveKeyForReuse":false}""", true, false)]
    [InlineData("""{"SaveKeyForReuse":false}""", "broken", true, true)]
    public void Store_KeepsTheCurrentSavedKeyChoice(string? before, string after, bool hasKey, bool expected)
    {
        if (before is not null) File.WriteAllText(Config, before);
        _store.Prepare("1.0.0", "1.1.0", FakePackage());
        File.WriteAllText(Config, after);
        if (hasKey) File.WriteAllBytes(KeyFile, [1, 2, 3]);
        _store.MarkRequested(_store.Read()!, true);
        _store.Reconcile("1.0.0");
        Assert.True(ConfigurationService.TryLoad(Config, out var prefs));
        Assert.Equal(expected, prefs.SaveKeyForReuse);
        Assert.Equal(hasKey, File.Exists(KeyFile));
    }

    [Theory]
    [InlineData(null, """{"BitrateKbps":"bad"}""")]
    [InlineData("""{"SaveKeyForReuse":false}""", """{"BitrateKbps":"bad"}""")]
    [InlineData("""{"SaveKeyForReuse":true}""", """{"BitrateKbps":"bad"}""")]
    [InlineData("""{"SaveKeyForReuse":false}""", """{"SaveKeyForReuse":"yes"}""")]
    [InlineData("""{"SaveKeyForReuse":false}""", """{"SettingsVersion":99}""")]
    [InlineData("""{"SaveKeyForReuse":false}""", "not json")]
    [InlineData("""{"SaveKeyForReuse":false}""", "")]
    [InlineData("""{"SaveKeyForReuse":false}""", null)]
    [InlineData(null, null)]
    [InlineData("", """{"SaveKeyForReuse":true,"SaveAlsoKeyForReuse":true}""")]
    [InlineData("""{"BitrateKbps":"bad"}""", """{"SaveKeyForReuse":true}""")]
    [InlineData("not json", "not json")]
    public void Rollback_WithMalformedSettings_KeepsSavedKeys(string? before, string? after)
    {
        var previous = AppDataPaths.DataDirectory;
        AppDataPaths.UseDirectoryForTests(_data);
        StreamKeyStore.StorageDirectory = _data;
        try
        {
            if (before is not null) File.WriteAllText(Config, before);
            _store.Prepare("1.0.0", "1.1.0", FakePackage());
            File.Delete(Config);
            if (after is not null) File.WriteAllText(Config, after);
            foreach (var slot in new[] { StreamKeySlot.Primary, StreamKeySlot.Also })
            {
                Assert.True(StreamKeyStore.TrySave(slot, "rollback-dummy-key", out _));
            }

            _store.MarkRequested(_store.Read()!, true);
            _store.Reconcile("1.0.0");

            // The next launch of the earlier version, which deletes keys whose reuse is off.
            var session = new PreferencesSession();
            var restored = session.RestoreKeys(session.Load());
            Assert.Equal("rollback-dummy-key", restored.PrimaryKey);
            Assert.Equal("rollback-dummy-key", restored.AlsoKey);
        }
        finally
        {
            StreamKeyStore.ResetForTests();
            AppDataPaths.UseDirectoryForTests(previous);
        }
    }

    [Fact]
    public async Task StagedCheck_WaitsItsTurnInsteadOfRefusing()
    {
        var package = MakePackage(Path.Combine(_dir, "feed"), "1.0.1");
        Directory.CreateDirectory(Path.GetDirectoryName(_store.StagingDirectory)!);
        using var held = new FileStream(_store.StagingDirectory + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        await Assert.ThrowsAsync<IOException>(() => StagedUpdateCheck.RunAsync(
            package, "1.0.1", _store.StagingDirectory, _data, default, (_, _, _) => Task.FromResult(0)));
    }

    private static string MakePackage(string dir, string version, string? extraEntry = null)
    {
        Directory.CreateDirectory(dir);
        var package = Path.Combine(dir, $"PulseCastApp-{version}-full.nupkg");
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
            <description>PulseCast</description><channel>win</channel><mainExe>PulseCast.App.exe</mainExe><os>win</os><rid>win-x64</rid>
            </metadata></package>
            """);
        Add("lib/app/pulsecast.installed", version);
        Add("lib/app/PulseCast.App.exe", "exe");
        if (extraEntry is not null) Add(extraEntry, "x");
        return package;
    }

    private string MakeFeed()
    {
        var feed = Path.Combine(_dir, "feed");
        var package = MakePackage(feed, "1.0.1");
        var bytes = File.ReadAllBytes(package);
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
        return feed;
    }

    private VelopackUpdateSource Source(string feed, Func<int> exitCode) => new(
        new SimpleFileSource(new DirectoryInfo(feed)),
        new TestVelopackLocator("PulseCastApp", "1.0.0", Directory.CreateDirectory(Path.Combine(_dir, "packages")).FullName),
        _dir, _store, (_, _, _) => Task.FromResult(exitCode()));

    [Fact]
    public async Task Velopack_OffersOnlyUpdatesThatPassTheStagedCheck()
    {
        var feed = MakeFeed();
        var refused = Source(feed, () => StagedUpdateCheck.RefusedExitCode);
        await Assert.ThrowsAsync<InvalidDataException>(() => refused.DownloadNewerAsync(CancellationToken.None));
        Assert.Null(refused.PendingVersion);
        Assert.Null(await refused.DownloadNewerAsync(CancellationToken.None)); // not retried

        _store.Skip("0.0.1");
        var accepted = Source(feed, () => 0);
        Assert.Equal("1.0.1", await accepted.DownloadNewerAsync(CancellationToken.None));
        Assert.Equal("1.0.1", accepted.PendingVersion);
    }

    [Fact]
    public async Task StagedCheck_RunsBesideTheAppOnACopyOfSettings()
    {
        File.WriteAllText(Config, """{"BitrateKbps":3000}""");
        var package = MakePackage(Path.Combine(_dir, "feed"), "1.0.1");
        var outcome = await StagedUpdateCheck.RunAsync(package, "1.0.1", _store.StagingDirectory, _data, CancellationToken.None,
            (exe, settings, _) =>
            {
                Assert.StartsWith(_store.StagingDirectory, exe);
                Assert.NotEqual(Config, settings);
                Assert.Equal(File.ReadAllText(Config), File.ReadAllText(settings));
                return Task.FromResult(StagedUpdateCheck.RunSelfCheck([StagedUpdateCheck.Argument, settings]));
            });
        Assert.Equal(StagedCheckOutcome.Passed, outcome);
        Assert.False(Directory.Exists(_store.StagingDirectory));
    }

    [Fact]
    public async Task StagedCheck_RefusesWrongVersionAndEscapingEntries()
    {
        var package = MakePackage(Path.Combine(_dir, "a"), "1.0.1");
        var escaping = MakePackage(Path.Combine(_dir, "b"), "1.0.1", "lib/app/../../evil.txt");
        Task<int> Never(string a, string b, CancellationToken c) => throw new InvalidOperationException();
        Assert.Equal(StagedCheckOutcome.Refused, await StagedUpdateCheck.RunAsync(package, "1.0.2", _store.StagingDirectory, _data, default, Never));
        Assert.Equal(StagedCheckOutcome.Refused, await StagedUpdateCheck.RunAsync(escaping, "1.0.1", _store.StagingDirectory, _data, default, Never));
    }

    [Theory]
    [InlineData("1.0.0", "1.9.9", false, null)]
    [InlineData("1.2.0", "1.2.0", false, null)]
    [InlineData("2.0", "3.0", false, "needs PulseCast 2.0.0 or newer")]
    [InlineData("1.0.0", "1.1.0", false, "made for PulseCast 1.1.0 or older")]
    [InlineData(null, "1.9.9", false, "doesn't say which")]
    [InlineData("2.0.0", "1.0.0", false, "doesn't say which")]
    [InlineData("1.0.0", "1.9.9", true, "Safe Mode")]
    public void Policy_RefusesIncompatibleExtensionsPlainly(string? min, string? max, bool safe, string? reason)
    {
        var result = CompatibilityPolicy.CheckExtension(new ExtensionCompatibility("Clock", min, max), new Version(1, 2, 0, 0), safe);
        Assert.Equal(reason is null, result.Allowed);
        if (reason is not null) Assert.Contains(reason, result.Reason);
    }

    [Fact]
    public void Policy_TreatsNewerSettingsFormatAsUnreadable()
    {
        Assert.True(CompatibilityPolicy.CanReadSettings(new JsonObject { ["SettingsVersion"] = 1 }));
        File.WriteAllText(Config, """{"SettingsVersion":2}""");
        Assert.False(ConfigurationService.TryLoad(Config, out _));
        Assert.Equal(StagedUpdateCheck.RefusedExitCode, StagedUpdateCheck.RunSelfCheck([StagedUpdateCheck.Argument, Config]));
    }
}

[Collection("PulseCastConfigFile")]
public class UpdateSafetyHostTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("pc-safety-host-").FullName;

    public UpdateSafetyHostTests() => Reset();

    public void Dispose()
    {
        Reset();
        Directory.Delete(_dir, recursive: true);
    }

    private static void Reset()
    {
        SafeMode.IsActive = false;
        SafeMode.MarkStarted();
        StreamKeyStore.ResetForTests();
        File.Delete(ConfigurationService.ConfigFilePath);
    }

    [Fact]
    public void SafeMode_StartsAfterTwoFailedStarts_OrOnRequest()
    {
        Assert.False(SafeMode.Begin(_dir, false));
        Assert.False(SafeMode.Begin(_dir, false));
        Assert.True(SafeMode.Begin(_dir, false));
        Assert.False(SafeMode.ExtensionsEnabled);
        SafeMode.MarkStarted();
        Assert.False(SafeMode.Begin(_dir, false));
        SafeMode.MarkStarted();
        Assert.True(SafeMode.Begin(_dir, true));
    }

    [Fact]
    public void SafeMode_TurnsOffExtras_AndNeverWritesSettingsOrKeys()
    {
        ConfigurationService.Save(new StreamPreferences
        {
            FirstRunCompleted = true, SaveKeyForReuse = true, ReplayBufferEnabled = true,
            StudioModeEnabled = true, VirtualCameraEnabled = true, BitrateKbps = 3000
        });
        Assert.True(StreamKeyStore.TrySave(StreamKeySlot.Primary, "safe-mode-dummy", out _));
        var config = File.ReadAllBytes(ConfigurationService.ConfigFilePath);
        var key = File.ReadAllBytes(StreamKeyStore.FilePath(StreamKeySlot.Primary));

        SafeMode.IsActive = true;
        var session = new PreferencesSession();
        var loaded = session.Load();
        Assert.False(loaded.Preferences.ReplayBufferEnabled);
        Assert.False(loaded.Preferences.StudioModeEnabled);
        Assert.False(loaded.Preferences.VirtualCameraEnabled);
        Assert.Equal(3000, loaded.Preferences.BitrateKbps);
        Assert.Equal("safe-mode-dummy", session.RestoreKeys(loaded).PrimaryKey);
        session.SaveForStart(MockHardwareHarness.SyntheticConfig(), false, false, false);
        Assert.False(session.TryChangeReuse(StreamKeySlot.Primary, false, false, null, out _));
        Assert.False(StreamKeyStore.Delete(StreamKeySlot.Primary));
        Assert.False(StreamKeyStore.TrySave(StreamKeySlot.Primary, "other-dummy-key", out _));

        Assert.Equal(config, File.ReadAllBytes(ConfigurationService.ConfigFilePath));
        Assert.Equal(key, File.ReadAllBytes(StreamKeyStore.FilePath(StreamKeySlot.Primary)));
    }

    [Fact]
    public async Task SafeMode_KeepsThePhoneCameraOff()
    {
        await using var service = new StreamService();
        SafeMode.IsActive = true;
        var view = new CameraLayoutController(service).UseMyPhone(_ => { });
        Assert.Contains("Safe Mode", view.Activity);
        Assert.False(service.PhoneCamera.IsRunning);
    }

    [Fact]
    public void NoRollback_AddsNoControls() => WithForm(null, (form, _, _, _) =>
        Assert.Empty(form.Controls.Find("rollbackButton", true)));

    [Fact]
    public void OneClick_RollsBack() => WithForm("1.0.0", (form, host, _, rollback) =>
    {
        var button = Find<Button>(form, "rollbackButton");
        Assert.True(button.Visible);
        Assert.True(form.ClientRectangle.Contains(form.RectangleToClient(button.RectangleToScreen(button.ClientRectangle))));
        Assert.Contains("1.0.0", Find<Label>(form, "updateSafetyText").Text);
        button.PerformClick();
        Pump(() => form.IsDisposed);
        Assert.True(host.Finish());
        Assert.Equal(1, rollback.Rollbacks);
    });

    [Fact]
    public void CleanSession_RemovesRollback() => WithForm("1.0.0", (form, host, service, rollback) =>
    {
        GoLive(form, service);
        host.Refresh();
        Assert.False(Find<Button>(form, "rollbackButton").Visible);
        Assert.False(rollback.Discarded);
        Find<Button>(form, "stopStreamButton").PerformClick();
        Pump(() => rollback.Discarded);
        host.Refresh();
        Assert.False(Find<Button>(form, "rollbackButton").Visible);
    });

    [Fact]
    public void StopRightAfterEncoderExit_KeepsRollback() => WithForm("1.0.0", (form, _, service, rollback) =>
    {
        GoLive(form, service);
        using var encoder = Process.GetProcessById(_process!.Id); // the service may dispose its own handle
        encoder.Kill(entireProcessTree: true);
        encoder.WaitForExit();
        var stop = form.Session.StopAsync();
        Pump(() => stop.IsCompleted);
        Assert.False(rollback.Discarded);
    });

    private Process? _process;

    [Fact]
    public void ClosingDuringReconnectBackoff_DefersUpdate() => WithForm(null, (form, host, service, _) =>
    {
        service.AutoRepublishOnRtmpDisconnect = true;
        service.RepublishBackoff = TimeSpan.FromSeconds(20);
        GoLive(form, service, StreamStatus.Reconnecting);
        var settle = Stopwatch.StartNew();
        Pump(() => settle.ElapsedMilliseconds > 1000);
        form.Close();
        Pump(() => form.IsDisposed);
        Assert.False(host.Finish());
    }, disconnects: true);



    private void WithForm(string? previous, Action<MainForm, QuietUpdateHost, StreamService, UpdateSafetyTests.FakeRollback> body, bool disconnects = false)
    {
        var service = new StreamService(info => disconnects
            ? MockHardwareHarness.CreateRedirectedProcess(info, "exit -10053", "exit 1")
            : _process = MockHardwareHarness.CreateIdleProcess())
        {
            FfmpegPath = MockHardwareHarness.CreateStubFfmpeg(out var stubDir),
            GracefulQuitDeadline = TimeSpan.FromMilliseconds(200),
            ForcedExitDeadline = TimeSpan.FromSeconds(2),
            DrainDeadline = TimeSpan.FromMilliseconds(200),
            EncoderProbe = new FfmpegProbe(new FakeFfmpegProbeRunner(["h264_mf"]))
        };
        var rollback = new UpdateSafetyTests.FakeRollback { Previous = previous };
        var updater = new QuietUpdater(new QuietUpdaterTests.FakeSource(), _dir, () => false, rollback);
        updater.BeginLaunch();
        updater.CheckOnceAsync().GetAwaiter().GetResult();
        Exception? fault = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var form = new MainForm(service)
                {
                    SuppressFirstRunGuide = true, StartPosition = FormStartPosition.Manual,
                    Location = new Point(-4000, -4000), Size = new Size(880, 640)
                };
                using var host = new QuietUpdateHost(form, updater);
                host.Start();
                form.Show();
                Application.DoEvents();
                body(form, host, service, rollback);
            }
            catch (Exception ex)
            {
                fault = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        try
        {
            Assert.True(thread.Join(TimeSpan.FromSeconds(25)), "STA update safety test timed out.");
            Assert.Null(fault);
        }
        finally
        {
            MockHardwareHarness.DeleteQuietly(stubDir);
        }
    }

    private static void GoLive(MainForm form, StreamService service, StreamStatus expected = StreamStatus.Running)
    {
        Find<ComboBox>(form, "destinationComboBox").SelectedItem = OutputDestination.LocalTest;
        Find<TextBox>(form, "serverUrlTextBox").Text = "rtmp://localhost/live";
        Find<TextBox>(form, "streamKeyTextBox").Text = "update-dummy";
        Find<ComboBox>(form, "inputKindComboBox").SelectedIndex = 0;
        Find<Button>(form, "startStreamButton").PerformClick();
        Pump(() => service.Status == expected && !form.Session.StartRequested);
    }

    private static T Find<T>(Control root, string name) where T : Control => (T)root.Controls.Find(name, true)[0];

    private static void Pump(Func<bool> done)
    {
        var clock = Stopwatch.StartNew();
        while (!done())
        {
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), "Timed out.");
            Application.DoEvents();
            Thread.Sleep(10);
        }
    }
}
