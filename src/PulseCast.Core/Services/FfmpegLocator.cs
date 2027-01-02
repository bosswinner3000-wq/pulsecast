namespace PulseCast.App.Services;

/// <summary>
/// Resolves an FFmpeg executable using the Milestone 1.2 discovery order:
/// configured absolute/relative path (exact) → app-local binary → PATH name lookup.
/// Explicit paths that do not exist fail closed (no silent fallback to another binary).
/// </summary>
public static class FfmpegLocator
{
    public const string DefaultFileName = "ffmpeg";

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
