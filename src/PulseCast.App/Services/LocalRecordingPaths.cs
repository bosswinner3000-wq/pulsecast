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

        Directory.CreateDirectory(directory);
    }

    public static string DefaultRecordingPath() =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
            "PulseCast",
            "recording.mp4");
}
