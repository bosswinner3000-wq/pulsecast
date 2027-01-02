using System.Text.RegularExpressions;
using PulseCast.App.Services;

namespace PulseCast.Studio.ViewModels;

/// <summary>Wording for exceptions the engine reports as "Type: detail".</summary>
internal static partial class PlainMessages
{
    internal const string Unexpected = "Something went wrong. Try again, or restart PulseCast if this keeps happening.";
    internal const string FolderDenied = "Windows didn't allow access to a file or folder. If you're recording, choose another folder and try again.";
    internal const string FolderMissing = "A file or folder PulseCast needs is missing. If you're recording, choose another folder and try again.";
    private const string PrivacyStopFailed = "Everything is hidden, but stopping failed: ";
    private static readonly Regex EmbeddedException = new(@"\b\w+Exception: ");

    /// <summary>The exception text inside a status or lane line, or null.</summary>
    public static string? ExceptionIn(string? text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        var match = EmbeddedException.Match(text);
        return match.Success ? text[match.Index..] : null;
    }

    private static string? Failure(string text)
    {
        if (text.StartsWith(PrivacyStopFailed, StringComparison.Ordinal))
            return PrivacyStopFailed + Describe(text[PrivacyStopFailed.Length..]);

        switch (text)
        {
            case SafeMode.ReadOnlyNotice or LocalRecordingPaths.FolderUnavailableMessage or VerticalRecording.StartFailedMessage or VerticalRecording.StalledMessage
                or EncoderLabels.FallbackUnavailableHelp or "Capture stopped while starting. Try again.":
                return text;
            case "Capture source is already closed.":
                return "That screen or window is closed. Choose a screen or window again.";
            case "Record to this PC requires LocalRecordingPath." or "RecordLocally requires LocalRecordingPath.":
                return "Choose a folder for your recordings.";
            case "Start was canceled by privacy off.":
                return "Starting was canceled.";
            case "Stream is already starting or running.":
                return "PulseCast is already starting or running.";
            case "Republish was not attempted." or "WindowsCapture republish requires an active CaptureSession.":
                return ReconnectFailed;
            case "FFmpeg process failed to start." or "Also-send-to FFmpeg process failed to start."
                or "BeginAccept must be called first." or "Pipe missing." or "Video pipe missing." or "Audio pipe missing."
                or "Landscape client is not connected." or "Landscape pipe was replaced." or "Capture bridge is stopping.":
                return VideoFailed;
        }

        return text.StartsWith("Capture named pipes did not connect", StringComparison.Ordinal)
               || text.StartsWith("FFmpeg exited during capture pipe connect", StringComparison.Ordinal)
               || text.StartsWith("WindowsCapture requires ", StringComparison.Ordinal)
               || (text.StartsWith("Also send to requires ", StringComparison.Ordinal) && text.EndsWith("capture bridge.", StringComparison.Ordinal))
            ? VideoFailed
            : null;
    }

    private static string Unknown(string type, string detail)
    {
        if (detail.StartsWith(AlsoPrefix, StringComparison.Ordinal))
        {
            var inner = detail[AlsoPrefix.Length..];
            return "Second destination: " + (Known(inner) ?? inner);
        }

        // Validation wording that has no plainer version yet is still the user's to act on.
        if ((detail.StartsWith("RTMP / RTMPS URL ", StringComparison.Ordinal)
            || detail.StartsWith("SRT URL ", StringComparison.Ordinal) || detail.StartsWith("WHIP URL ", StringComparison.Ordinal)))
            return detail;

        return type switch
        {
            "UnauthorizedAccessException" => FolderDenied,
            "DirectoryNotFoundException" or "DriveNotFoundException" or "PathTooLongException" => FolderMissing,
            _ => Unexpected
        };
    }
}
