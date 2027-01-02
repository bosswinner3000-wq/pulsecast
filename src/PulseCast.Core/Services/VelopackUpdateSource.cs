using System.Diagnostics;
using System.Security.Cryptography;
using Velopack;
using Velopack.Locators;
using Velopack.Sources;

namespace PulseCast.App.Services;

/// <summary>Velopack updates from the separate public releases repository. No token is used.</summary>
internal sealed class VelopackUpdateSource : IAppUpdateSource, IUpdateRollbackSource
{
    internal const string FeedUrl = "https://github.com/bosswinner3000-wq/pulsecast-releases";
    internal const string VerifiedFileName = "update-verified.txt";

    /// <summary>Local feed folder for the installer smoke test. Honored only in simulated-camera mode.</summary>
    internal const string TestFeedVariable = "PULSECAST_TEST_UPDATE_FEED";

    private readonly UpdateManager _manager;
    private readonly IVelopackLocator _locator;
    private readonly string _verifiedPath;
    private readonly UpdateRollbackStore? _safety;
    private readonly Func<string, string, CancellationToken, Task<int>>? _launchCheck;

    internal VelopackUpdateSource(IUpdateSource source, IVelopackLocator locator, string stateDirectory,
        UpdateRollbackStore? safety = null, Func<string, string, CancellationToken, Task<int>>? launchCheck = null)
    {
        _safety = safety;
        _launchCheck = launchCheck;
        _locator = locator;
        _verifiedPath = Path.Combine(stateDirectory, VerifiedFileName);
        // Full packages only, so every applied file matches the SHA-256 published in the feed.
        _manager = new UpdateManager(
            source, new UpdateOptions { AllowVersionDowngrade = false, MaximumDeltasBeforeFallback = -1 }, locator);
    }

    /// <summary>Returns null when this build cannot update, such as a dev build.</summary>
    public static QuietUpdater? CreateForInstalledApp()
    {
        try
        {
            if (!File.Exists(Path.Combine(AppContext.BaseDirectory, AppDataPaths.InstalledMarkerFileName)))
            {
                return null;
            }

            var state = QuietUpdater.DefaultStateDirectory;
            var data = AppDataPaths.InstalledDataDirectory(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
            var safety = new UpdateRollbackStore(SafetyDirectory, data);
            var source = new VelopackUpdateSource(CreateFeed(), VelopackLocator.Current, state, safety);
            return source.IsSupported ? new QuietUpdater(source, state, OtherInstanceRunning, source) : null;
        }
        catch
        {
            return null;
        }
    }

    private static string SafetyDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PulseCast", "updates");

    private static IUpdateSource CreateFeed()
    {
        var testFeed = Environment.GetEnvironmentVariable(TestFeedVariable);
        if (!string.IsNullOrWhiteSpace(testFeed)
            && string.Equals(Environment.GetEnvironmentVariable("PULSECAST_CAMERA_BACKEND"), "sim", StringComparison.OrdinalIgnoreCase)
            && Path.IsPathFullyQualified(testFeed) && !testFeed.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return new SimpleFileSource(new DirectoryInfo(testFeed));
        }

        return new GithubSource(FeedUrl, null, false, new HttpsOnlyDownloader(new HttpClientFileDownloader()));
    }

    // Velopack stops every process in the install folder, which could be another live copy.
    internal static bool OtherInstanceRunning()
    {
        using var self = Process.GetCurrentProcess();
        var others = Process.GetProcessesByName(self.ProcessName);
        try
        {
            return others.Any(p => p.Id != self.Id && !IsStagedCheck(p));
        }
        finally
        {
            foreach (var p in others) p.Dispose();
        }
    }

    private static bool IsStagedCheck(Process process)
    {
        try
        {
            return process.MainModule?.FileName.StartsWith(Path.Combine(SafetyDirectory, "staging") + "\\",
                StringComparison.OrdinalIgnoreCase) == true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }

    public bool IsSupported => _manager.IsInstalled && !_manager.IsPortable;

    public string? PendingVersion => VerifiedPending()?.Version.ToString();

    public async Task<string?> DownloadNewerAsync(CancellationToken cancellationToken)
    {
        var info = await _manager.CheckForUpdatesAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
        if (info is null || info.IsDowngrade)
        {
            return null;
        }

        var target = info.TargetFullRelease;
        if (!IsSha256(target.SHA256) || string.IsNullOrEmpty(target.FileName)
            || Path.GetFileName(target.FileName) != target.FileName)
        {
            throw new InvalidDataException("Update feed entry has no valid SHA-256 or file name.");
        }

        var version = target.Version.ToString();
        if (_safety is not null)
        {
            if (_safety.SkippedVersion == version) return null;
            if (InstalledPackage() is { } installed) _safety.KeepInstalledPackage(installed);
        }

        await _manager.DownloadUpdatesAsync(info, null, cancellationToken).ConfigureAwait(false);
        var path = PackagePath(target);
        if (!Matches(path, target.SHA256))
        {
            File.Delete(path);
            throw new InvalidDataException("Update package failed its SHA-256 check.");
        }

        if (_safety is not null && VerifiedPending()?.FileName != target.FileName)
        {
            var outcome = await StagedUpdateCheck.RunAsync(
                path, version, _safety.StagingDirectory, _safety.DataDirectory, cancellationToken, _launchCheck)
                .ConfigureAwait(false);
            if (outcome != StagedCheckOutcome.Passed)
            {
                _safety.Skip(version);
                File.Delete(path);
                throw new InvalidDataException("The staged update failed its check.");
            }
        }

        Directory.CreateDirectory(Path.GetDirectoryName(_verifiedPath)!);
        File.WriteAllLines(_verifiedPath, [target.FileName, target.SHA256]);
        return target.Version.ToString();
    }

    public void ApplyAfterExit(bool restart)
    {
        var pending = VerifiedPending() ?? throw new InvalidOperationException("No verified update is pending.");
        if (_safety is not null)
        {
            var kept = _safety.KeptPackage;
            if (kept is not null && VelopackAsset.FromNupkgNoChecksum(kept).Version != _manager.CurrentVersion) kept = null;
            _safety.Prepare(CurrentVersion, pending.Version.ToString(), kept ?? InstalledPackage());
        }

        _manager.WaitExitThenApplyUpdates(pending, silent: true, restart: restart);
    }

    private string CurrentVersion => _manager.CurrentVersion!.ToString();

    public string? ReconcileRollback()
    {
        var record = _safety?.Reconcile(CurrentVersion);
        if (record is not null) _safety!.DiscardKeptPackage();
        return record?.From;
    }

    public bool RestorePending => _safety?.RestorePending(CurrentVersion) == true;

    public void ValidateRollback() => ValidatedRollback();

    private (RollbackRecord Record, VelopackAsset Asset) ValidatedRollback()
    {
        var record = _safety?.Read();
        if (record is null || record.To != CurrentVersion)
        {
            throw new InvalidOperationException("No earlier version is kept.");
        }

        var kept = _safety!.PackagePath(record);
        if (!Matches(kept, record.Sha256)) throw new InvalidDataException("The earlier version failed its SHA-256 check.");
        var asset = VelopackAsset.FromNupkgNoChecksum(kept);
        if (asset.Version.ToString() != record.From || asset.PackageId != _manager.AppId)
        {
            throw new InvalidDataException("The kept package is not the earlier version.");
        }

        return (record, asset);
    }

    public void RollbackAfterExit()
    {
        var (record, asset) = ValidatedRollback();
        var kept = _safety!.PackagePath(record);
        Directory.CreateDirectory(_locator.PackagesDir!);
        File.Copy(kept, PackagePath(asset), overwrite: true);
        // A newer download must not be waiting when the earlier version starts.
        if (File.Exists(_verifiedPath)) File.Delete(_verifiedPath);
        _safety.KeepKeyDestinationsForRollback();
        _safety.MarkRequested(record, true);
        try
        {
            _manager.WaitExitThenApplyUpdates(asset, silent: true, restart: true);
        }
        catch
        {
            _safety.MarkRequested(record, false);
            throw;
        }
    }

    public void DiscardRollback() => _safety?.Discard();

    private string? InstalledPackage() =>
        _locator.GetLocalPackages().FirstOrDefault(p => p.Type == VelopackAssetType.Full && p.Version == _manager.CurrentVersion
                                                        && File.Exists(PackagePath(p))) is { } asset
            ? PackagePath(asset)
            : null;

    private VelopackAsset? VerifiedPending()
    {
        if (!IsSupported || _manager.UpdatePendingRestart is not { } pending || !File.Exists(_verifiedPath))
        {
            return null;
        }

        var lines = File.ReadAllLines(_verifiedPath);
        return lines.Length == 2 && lines[0] == pending.FileName && IsSha256(lines[1])
               && (_safety is null || _safety.SkippedVersion != pending.Version.ToString())
               && Matches(PackagePath(pending), lines[1])
            ? pending
            : null;
    }

    private string PackagePath(VelopackAsset asset) => Path.Combine(_locator.PackagesDir!, asset.FileName);

    private static bool IsSha256(string? value) => value is { Length: 64 } && value.All(Uri.IsHexDigit);

    private static bool Matches(string path, string sha256)
    {
        if (!File.Exists(path)) return false;
        using var stream = File.OpenRead(path);
        return string.Equals(Convert.ToHexString(SHA256.HashData(stream)), sha256, StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>Refuses any update request that is not HTTPS. HttpClient already refuses HTTPS-to-HTTP redirects.</summary>
internal sealed class HttpsOnlyDownloader(IFileDownloader inner) : IFileDownloader
{
    public Task DownloadFile(string url, string targetFile, Action<int> progress,
        IDictionary<string, string>? headers = null, double timeout = 30, CancellationToken cancelToken = default) =>
        inner.DownloadFile(Require(url), targetFile, progress, headers, timeout, cancelToken);

    public Task<byte[]> DownloadBytes(string url, IDictionary<string, string>? headers = null, double timeout = 30) =>
        inner.DownloadBytes(Require(url), headers, timeout);

    public Task<string> DownloadString(string url, IDictionary<string, string>? headers = null, double timeout = 30) =>
        inner.DownloadString(Require(url), headers, timeout);

    private static string Require(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
            ? url
            : throw new InvalidOperationException("Updates require HTTPS.");
}
