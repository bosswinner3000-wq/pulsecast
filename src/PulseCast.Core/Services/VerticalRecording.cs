using System.Globalization;
using PulseCast.App.Models;

namespace PulseCast.App.Services;

/// <summary>
/// Separate vertical recording: "Record to this PC" under Also send to writes the
/// portrait canvas to its own MP4, through its own encoder process.
/// </summary>
public static class VerticalRecording
{
    public const string FilePrefix = "vertical-";

    public const string StartFailedMessage =
        "The vertical recording could not start. Check that the recording folder can be written to.";

    public const string StalledMessage = "The vertical recording stopped responding and was ended.";

    /// <summary>The recording path also picks the vertical folder, so it stays editable for either recording.</summary>
    public static bool UsesRecordingPath(bool saveCopy, string? destination, string? alsoSendTo) =>
        saveCopy || OutputDestination.IsRecordOnly(destination) || IsSelected(alsoSendTo);

    public static bool IsSelected(string? alsoSendTo) =>
        DualOutput.IsEnabled(alsoSendTo) && OutputDestination.IsRecordOnly(alsoSendTo);

    /// <summary>True when no output of the session reaches viewers. Use this for wording.</summary>
    public static bool RecordsOnly(string? destination, string? alsoSendTo) =>
        OutputDestination.IsRecordOnly(destination) && !NeedsPublishDetails(alsoSendTo);

    /// <summary>True when the second destination needs a server URL and stream key.</summary>
    public static bool NeedsPublishDetails(string? alsoSendTo) =>
        DualOutput.IsEnabled(alsoSendTo) && !IsSelected(alsoSendTo);

    /// <summary>
    /// Vertical files go beside the landscape recording. A blank or unusable
    /// landscape path falls back to the default recording folder.
    /// </summary>
    public static string FolderFor(string? landscapeRecordingPath)
    {
        var fallback = Path.GetFullPath(
            Path.GetDirectoryName(LocalRecordingPaths.DefaultRecordingPath()) ?? string.Empty);
        if (string.IsNullOrWhiteSpace(landscapeRecordingPath))
        {
            return fallback;
        }

        var trimmed = landscapeRecordingPath.Trim();
        if (trimmed.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || !Path.IsPathFullyQualified(trimmed))
        {
            return fallback;
        }

        try
        {
            return Path.GetDirectoryName(Path.GetFullPath(trimmed)) ?? fallback;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException)
        {
            return fallback;
        }
    }

    /// <summary>A new file name for each session, so earlier vertical recordings are kept.</summary>
    public static string NewFilePath(string? landscapeRecordingPath, DateTime now)
    {
        var folder = FolderFor(landscapeRecordingPath);
        var stem = FilePrefix + now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var taken = FullPathOrNull(landscapeRecordingPath);

        var candidate = Path.Combine(folder, stem + ".mp4");
        for (var n = 2;
             File.Exists(candidate) || string.Equals(candidate, taken, StringComparison.OrdinalIgnoreCase);
             n++)
        {
            candidate = Path.Combine(folder, $"{stem}-{n}.mp4");
        }

        return candidate;
    }

    /// <summary>Help text shown under Also send to.</summary>
    public static string DescribeChoice(string? alsoSendTo, string? landscapeRecordingPath) =>
        IsSelected(alsoSendTo)
            ? $"Records the vertical canvas to a new file each time in {FolderFor(landscapeRecordingPath)}. The file is finished when you stop."
            : DualOutput.ReceiverProofHonesty;

    /// <summary>Lane note after the recorder exits.</summary>
    internal static string DescribeOutcome(string path, bool finishedCleanly, bool fileExists)
    {
        if (!fileExists)
        {
            return "No vertical recording was saved.";
        }

        return finishedCleanly
            ? $"Saved to {path}"
            : $"The vertical recording may be incomplete: {path}";
    }

    internal static bool IsRecordingLane(StreamConfig? lane) =>
        lane is { PublishCanvas: OutputCanvas.Vertical, IsRecordOnly: true }
        && !string.IsNullOrWhiteSpace(lane.LocalRecordingPath);

    /// <summary>Creates the folder and proves it is writable before the recorder starts.</summary>
    internal static void PrepareFolder(string path)
    {
        LocalRecordingPaths.EnsureParentDirectory(path);
        using var probe = new FileStream(
            path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
    }

    internal static bool HasContent(string path)
    {
        try
        {
            var info = new FileInfo(path);
            return info.Exists && info.Length > 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static string? FullPathOrNull(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        try
        {
            return Path.GetFullPath(path.Trim());
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException)
        {
            return null;
        }
    }
}
