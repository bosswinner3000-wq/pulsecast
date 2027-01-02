using System.Globalization;

namespace PulseCast.App.Services;

/// <summary>
/// Save-a-copy path rules that must not depend on the WinForms toggle state.
/// </summary>
public static class LocalRecordingPaths
{
    /// <summary>
    /// Keep a custom path even when Save a copy is off, so turning the toggle back on
    /// restores what the user typed. Blank paths stay unset.
    /// </summary>
    public static string? PathToPersist(string? path)
        => string.IsNullOrWhiteSpace(path) ? null : path.Trim();

    public const string FolderUnavailableMessage =
        "PulseCast can't use your recording folder. Check that the drive is connected and has free space, or choose another folder.";

    /// <summary>True when a folder or file name after the drive or share has a character Windows refuses.</summary>
    internal static bool HasInvalidName(string path)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var rest = path[(Path.GetPathRoot(path)?.Length ?? 0)..];
        return rest.Split(['\\', '/']).Any(name => name.IndexOfAny(invalid) >= 0);
    }

    /// <summary>
    /// Create the parent of the recording file before FFmpeg starts. A fresh machine
    /// does not have Videos\PulseCast, and FFmpeg will not create it.
    /// </summary>
    public static void EnsureParentDirectory(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var directory = Path.GetDirectoryName(path);
        if (string.IsNullOrEmpty(directory))
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(directory);
        }
        catch (IOException ex)
        {
            // Still an IOException, with the original kept for diagnostics.
            throw new IOException(FolderUnavailableMessage, ex);
        }
    }

    /// <summary>
    /// The file one launch writes. The default name always gets the date and time. A custom
    /// name is used as is while it is free; after that it gets the date and time too.
    /// </summary>
    public static string NewFilePath(string chosen, DateTime now, string? reserved = null)
    {
        bool Taken(string path) => IsTaken(path)
            || (reserved is not null && string.Equals(
                Path.GetFullPath(path), Path.GetFullPath(reserved), StringComparison.OrdinalIgnoreCase));

        if (!IsDefault(chosen) && !Taken(chosen))
        {
            return chosen;
        }

        var folder = Path.GetDirectoryName(chosen) ?? string.Empty;
        var extension = Path.GetExtension(chosen);
        var stem = Path.GetFileNameWithoutExtension(chosen) + "-"
                   + now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var candidate = Path.Combine(folder, stem + extension);
        for (var n = 2; Taken(candidate); n++)
        {
            candidate = Path.Combine(folder, $"{stem}-{n}{extension}");
        }

        return candidate;
    }

    /// <summary>The default path is only a base name; each recording adds the date and time.</summary>
    public static bool IsDefault(string? path) =>
        string.Equals(path?.Trim(), DefaultRecordingPath(), StringComparison.OrdinalIgnoreCase);

    private static bool IsTaken(string path) => File.Exists(path) || Directory.Exists(path);

    public static string DefaultRecordingPath() =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
            "PulseCast",
            "recording.mp4");
}
