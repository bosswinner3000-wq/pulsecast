using System.Diagnostics;
using System.IO.Compression;
using System.Xml.Linq;

namespace PulseCast.App.Services;

internal enum StagedCheckOutcome { Passed, Refused }

/// <summary>
/// Unpacks a verified update beside the installed app and has the new version check itself
/// against a copy of the user's settings. The argument and exit codes are a fixed contract
/// between old and new versions.
/// </summary>
internal static class StagedUpdateCheck
{
    internal const string Argument = "--pulsecast-update-check";
    internal const int PassedExitCode = 0;
    internal const int RefusedExitCode = 3;
    /// <summary>Unexpected exits of one version, across launches, before it is refused.</summary>
    internal const int MaxFailedAttempts = 3;
    private const string ContentPrefix = "lib/app/";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

    public static bool IsRequested(string[] args) => args.Length > 0 && args[0] == Argument;

    /// <summary>Runs inside the staged version. Reads only the copy it is given.</summary>
    public static int RunSelfCheck(string[] args)
    {
        try
        {
            return args.Length == 2 && Path.IsPathFullyQualified(args[1]) && File.Exists(args[1])
                   && ConfigurationService.TryLoad(args[1], out _)
                ? PassedExitCode
                : RefusedExitCode;
        }
        catch
        {
            return RefusedExitCode;
        }
    }

    /// <summary>Throws when the check could not finish, so a later launch tries again.</summary>
    public static async Task<StagedCheckOutcome> RunAsync(
        string packagePath, string version, string staging, string dataDirectory, CancellationToken cancellationToken,
        Func<string, string, CancellationToken, Task<int>>? launch = null)
    {
        // One check at a time across copies of the app. A second copy fails here and retries on a later launch.
        Directory.CreateDirectory(Path.GetDirectoryName(staging)!);
        using var gate = new FileStream(staging + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        UpdateRollbackStore.DeleteDirectory(staging);
        var app = Path.Combine(staging, "app");
        Directory.CreateDirectory(app);
        try
        {
            var exe = Unpack(packagePath, app);
            var marker = Path.Combine(app, AppDataPaths.InstalledMarkerFileName);
            if (exe is null || !File.Exists(exe) || !File.Exists(marker) || File.ReadAllText(marker).Trim() != version)
            {
                return StagedCheckOutcome.Refused;
            }

            var settings = Path.Combine(staging, "settings-copy.json");
            var live = Path.Combine(dataDirectory, AppDataPaths.ConfigFileName);
            // Settings this version cannot read either must not block every update.
            if (File.Exists(live) && ConfigurationService.TryLoad(live, out _)) File.Copy(live, settings);
            else File.WriteAllText(settings, "{}");

            var code = await (launch ?? LaunchAsync)(exe, settings, cancellationToken).ConfigureAwait(false);
            // Beside the staging folder, which is deleted after every check and at launch.
            var failures = staging + ".failures";
            if (code == PassedExitCode || code == RefusedExitCode)
            {
                File.Delete(failures);
                return code == PassedExitCode ? StagedCheckOutcome.Passed : StagedCheckOutcome.Refused;
            }

            cancellationToken.ThrowIfCancellationRequested();
            var count = CountFailure(failures, version);
            if (count < MaxFailedAttempts)
            {
                throw new InvalidOperationException("The staged update check ended unexpectedly.");
            }

            File.Delete(failures);
            return StagedCheckOutcome.Refused;
        }
        catch (Exception ex) when (ex is InvalidDataException or System.Xml.XmlException)
        {
            return StagedCheckOutcome.Refused;
        }
        finally
        {
            try { UpdateRollbackStore.DeleteDirectory(staging); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static int CountFailure(string path, string version)
    {
        var lines = File.Exists(path) ? File.ReadAllLines(path) : [];
        var earlier = lines.Length == 2 && lines[0] == version && int.TryParse(lines[1], out var n) && n > 0 ? n : 0;
        var count = Math.Min(earlier, MaxFailedAttempts) + 1;
        File.WriteAllLines(path, [version, count.ToString(System.Globalization.CultureInfo.InvariantCulture)]);
        return count;
    }

    private static string? Unpack(string packagePath, string app)
    {
        using var zip = ZipFile.OpenRead(packagePath);
        var root = Path.GetFullPath(app) + Path.DirectorySeparatorChar;
        string? mainExe = null;
        foreach (var entry in zip.Entries)
        {
            var name = entry.FullName.Replace('\\', '/');
            if (!name.Contains('/') && name.EndsWith(".nuspec", StringComparison.OrdinalIgnoreCase))
            {
                using var spec = entry.Open();
                mainExe = XDocument.Load(spec).Descendants().FirstOrDefault(e => e.Name.LocalName == "mainExe")?.Value;
            }
            else if (name.StartsWith(ContentPrefix, StringComparison.OrdinalIgnoreCase) && !name.EndsWith('/'))
            {
                var target = Path.GetFullPath(Path.Combine(root, name[ContentPrefix.Length..]));
                if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException("Update package entry leaves its folder.");
                }

                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                entry.ExtractToFile(target, overwrite: true);
            }
        }

        return UpdateRollbackStore.IsPlainName(mainExe) ? Path.Combine(app, mainExe!) : null;
    }

    private static async Task<int> LaunchAsync(string exe, string settings, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(exe)! };
        start.ArgumentList.Add(Argument);
        start.ArgumentList.Add(settings);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("The staged update did not start.");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(Timeout);
        try
        {
            await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
            return process.ExitCode;
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); process.WaitForExit(5000); } catch (InvalidOperationException) { }
            cancellationToken.ThrowIfCancellationRequested();
            throw new TimeoutException("The staged update check timed out.");
        }
    }
}
