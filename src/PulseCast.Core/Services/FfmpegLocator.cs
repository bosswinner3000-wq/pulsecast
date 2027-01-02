using System.Security.Cryptography;
using System.Text.Json;

namespace PulseCast.App.Services;

/// <summary>
/// Resolves an FFmpeg executable in this order: configured absolute/relative path (exact)
/// → verified bundle in <c>ffmpeg\</c> beside the app → app-local binary → PATH name lookup.
/// Explicit paths that do not exist fail closed (no silent fallback to another binary).
/// A present bundle that fails verification also fails closed. See docs/FFMPEG.md.
/// </summary>
public static class FfmpegLocator
{
    public const string DefaultFileName = "ffmpeg";
    public const string BundleDirectoryName = "ffmpeg";
    public const string BundleManifestFileName = "ffmpeg-bundle.json";

    private static readonly object BundleGate = new();
    private static string? _verifiedBundleStamp;

    internal static string DescribeMissing(string? appBaseDirectory = null)
        => Directory.Exists(Path.Combine(appBaseDirectory ?? AppContext.BaseDirectory, BundleDirectoryName))
            ? "FFmpeg was not found or its files are damaged. Reinstall PulseCast to repair it."
            : "FFmpeg was not found. Place ffmpeg.exe next to the app, set an absolute FfmpegPath, or add it to PATH. PulseCast never downloads FFmpeg.";

    /// <summary>
    /// Checks the bundle manifest and the SHA-256 of every listed file. The hash catches
    /// damage and swapped files; it is not a code signature.
    /// </summary>
    internal static bool TryResolveBundle(string bundleDirectory, out string resolvedPath)
    {
        resolvedPath = string.Empty;
        try
        {
            var root = Path.GetFullPath(bundleDirectory);
            var manifestPath = Path.Combine(root, BundleManifestFileName);
            var manifestText = File.ReadAllText(manifestPath);
            using var manifest = JsonDocument.Parse(manifestText);
            var json = manifest.RootElement;
            if (!string.Equals(json.GetProperty("license").GetString(), "LGPL", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var files = new List<(FileInfo File, string Sha256)>();
            string? executable = null;
            foreach (var entry in json.GetProperty("files").EnumerateObject())
            {
                var name = entry.Name;
                var hash = entry.Value.GetString();
                if (name.Length == 0 || name != Path.GetFileName(name) || name.Contains(':') || hash is not { Length: 64 })
                {
                    return false;
                }

                var file = new FileInfo(Path.Combine(root, name));
                if (!file.Exists)
                {
                    return false;
                }

                files.Add((file, hash));
                if (name.Equals("ffmpeg.exe", StringComparison.OrdinalIgnoreCase))
                {
                    executable = file.FullName;
                }
            }

            // Windows loads DLLs from beside ffmpeg.exe, so none may be unlisted.
            var listed = files.Select(f => f.File.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (executable is null ||
                Directory.EnumerateFiles(root, "*.dll").Any(dll => !listed.Contains(Path.GetFileName(dll))))
            {
                return false;
            }

            var stamp = root + manifestText + string.Concat(files.Select(f => $"|{f.File.Length}:{f.File.LastWriteTimeUtc.Ticks}"));
            lock (BundleGate)
            {
                if (stamp != _verifiedBundleStamp)
                {
                    foreach (var (file, expected) in files)
                    {
                        using var stream = file.OpenRead();
                        if (!Convert.ToHexString(SHA256.HashData(stream)).Equals(expected, StringComparison.OrdinalIgnoreCase))
                        {
                            return false;
                        }
                    }

                    _verifiedBundleStamp = stamp;
                }
            }

            resolvedPath = executable;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException
                                       or KeyNotFoundException or InvalidOperationException or ArgumentException
                                       or NotSupportedException)
        {
            return false;
        }
    }

    public static bool TryResolve(
        string? configuredPathOrName,
        out string resolvedPath,
        string? appBaseDirectory = null)
    {
        resolvedPath = string.Empty;
        var candidate = string.IsNullOrWhiteSpace(configuredPathOrName)
            ? DefaultFileName
            : configuredPathOrName.Trim();

        if (LooksLikePath(candidate))
        {
            // Explicit path: exist → use it; missing → fail closed (do not search by basename).
            if (File.Exists(candidate))
            {
                resolvedPath = Path.GetFullPath(candidate);
                return true;
            }

            return false;
        }

        var baseDir = string.IsNullOrWhiteSpace(appBaseDirectory)
            ? AppContext.BaseDirectory
            : appBaseDirectory;

        if (candidate.Equals(DefaultFileName, StringComparison.OrdinalIgnoreCase) ||
            candidate.Equals("ffmpeg.exe", StringComparison.OrdinalIgnoreCase))
        {
            var bundle = Path.Combine(baseDir, BundleDirectoryName);
            if (Directory.Exists(bundle))
            {
                return TryResolveBundle(bundle, out resolvedPath);
            }
        }

        foreach (var name in CandidateFileNames(candidate))
        {
            var local = Path.Combine(baseDir, name);
            if (File.Exists(local))
            {
                resolvedPath = Path.GetFullPath(local);
                return true;
            }
        }

        if (TryFindOnPath(candidate, out var fromPath))
        {
            resolvedPath = fromPath;
            return true;
        }

        // If the configured value was just "ffmpeg", also try ffmpeg.exe on PATH.
        if (!candidate.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            && TryFindOnPath(candidate + ".exe", out fromPath))
        {
            resolvedPath = fromPath;
            return true;
        }

        return false;
    }

    private static bool LooksLikePath(string value)
        => value.Contains(Path.DirectorySeparatorChar)
           || value.Contains(Path.AltDirectorySeparatorChar)
           || Path.IsPathRooted(value);

    private static IEnumerable<string> CandidateFileNames(string configured)
    {
        yield return configured;
        if (!configured.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            yield return configured + ".exe";
        }
    }

    private static bool TryFindOnPath(string fileName, out string fullPath)
    {
        fullPath = string.Empty;
        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(pathEnv))
        {
            return false;
        }

        foreach (var segment in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = segment.Trim().Trim('"');
            if (trimmed.Length == 0)
            {
                continue;
            }

            string combined;
            try
            {
                combined = Path.Combine(trimmed, fileName);
            }
            catch (ArgumentException)
            {
                continue;
            }

            if (File.Exists(combined))
            {
                fullPath = Path.GetFullPath(combined);
                return true;
            }
        }

        return false;
    }
}
