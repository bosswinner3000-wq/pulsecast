using System.Text.RegularExpressions;
using PulseCast.App.Services;
using PulseCast.App.Validation;

namespace PulseCast.Studio.ViewModels;

/// <summary>
/// Plain wording for engine messages shown in the window. The engine keeps its own wording
/// for logs and reports. Unknown validation text passes through unchanged; unknown exceptions do not.
/// </summary>
internal static partial class PlainMessages
{
    internal const string RepairNeeded = "PulseCast is missing some files it needs for video. Reinstall PulseCast to fix this.";
    internal const string VideoFailed = "PulseCast couldn't start its video engine. Restart PulseCast, or reinstall it if this keeps happening.";
    internal const string ReconnectFailed = "Lost the connection to the server and couldn't reconnect. Check your internet connection and stream key.";
    internal const string CaptureLost = "The window you were sharing closed, or a sound device was disconnected.";
    internal const string Struggled = "Your PC had trouble keeping up during the last session. Try a lower video quality next time.";
    internal const string QualityLowered = "Video quality is lower. It takes effect the next time you start or the stream reconnects.";
    internal const string ProtocolNote = "SRT and WHIP haven't been fully tested with live servers yet, so try a short test stream first.";
    internal const string AlsoNote = "Sends a vertical version to this second destination. Two live destinations haven't been fully tested yet, so try a short test stream first.";

    private const string AlsoPrefix = "Also send to: ";
    private const string LaneFailed = ": Failed — ";
    private const string ExitPrefix = "FFmpeg exited unexpectedly with code ";

    private static readonly Regex ExceptionPrefix = new(@"^\w+Exception: ", RegexOptions.Compiled);

    public static string Describe(string text)
    {
        if (text.StartsWith(AlsoPrefix, StringComparison.Ordinal))
        {
            var inner = text[AlsoPrefix.Length..];
            var plain = inner switch
            {
                SrtEncryption.RequiredMessage => "This server used encryption before. Enter its passphrase in Settings under Advanced, or choose Stop requiring encryption.",
                SrtEncryption.SharedMessage => "Your main destination uses encryption on this same server. Enter its passphrase in Settings under Advanced, or use a different server.",
                _ => Known(inner)
            };
            return plain is null ? text : "Second destination: " + plain;
        }

        return Known(text) ?? text;
    }

    public static string Lane(string text)
    {
        var at = text.IndexOf(LaneFailed, StringComparison.Ordinal);
        if (at < 0) return text;
        var start = at + LaneFailed.Length;
        return text[..start] + Describe(text[start..]);
    }

    public static string Health(string text)
    {
        if (text == StepDownResult.AppliedFooter) return QualityLowered;
        return text
            .Replace("Frames are being dropped under load.", "Your video is getting choppy.")
            .Replace("Encoder looks overloaded — output is falling behind.", "Your PC is having trouble keeping up with the video.")
            .Replace(" Next: Lower video quality.", " Try lowering the video quality.");
    }

    public static string Notice(string text)
    {
        if (text.StartsWith("Session health:", StringComparison.Ordinal)) return Struggled;
        return text
            .Replace(PreferencesSession.ReuseSaveFailedNotice, "Could not save your choice about remembering the key.")
            .Replace(PreferencesSession.FirstRunSaveFailedNotice, "Could not save that you finished setup.")
            .Replace(PreferencesSession.StartSaveFailedNotice, "Could not save your settings, but PulseCast is starting anyway.");
    }

    public static string Command(string text) => text switch
    {
        "FFmpeg was not found, so PulseCast cannot write a playable replay MP4." => RepairNeeded,
        "Could not start FFmpeg to write the replay MP4." or "FFmpeg could not write a playable replay MP4."
            or "Replay save did not produce a playable MP4 container." or "Could not write the replay MP4."
            or "Replay buffer is disposed." => "Could not save the replay. Try again.",
        "FFmpeg timed out while writing the replay MP4." => "Saving the replay took too long. Try again.",
        _ when text.StartsWith("Replay path ", StringComparison.Ordinal)
            || text.StartsWith("Replay filename ", StringComparison.Ordinal) => "Could not save the replay in its folder.",
        _ => text
    };

    public static string Encoder(EncoderSelectionResult? chosen, bool fellBack = false) =>
        string.IsNullOrEmpty(chosen?.SelectedLabel) ? string.Empty
        : fellBack ? $"Encoder in use: {chosen.SelectedLabel}, because your graphics encoder isn't available."
        : $"Encoder in use: {chosen.SelectedLabel}";

    private static string? Known(string text)
    {
        switch (text)
        {
            case SrtEncryption.RequiredMessage:
                return ShellViewModel.SrtRequiredText;
            case SrtEncryption.SharedMessage:
                return ShellViewModel.SrtSharedText;
            case SrtEncryption.SpellingMessage:
                return text;
            case "Stream Key must not include leading or trailing whitespace.":
                return "Remove the spaces at the start or end of your stream key.";
            case "WHIP token must not include leading or trailing whitespace.":
                return "Remove the spaces at the start or end of your WHIP token.";
            case "WHIP token must not contain control characters.":
                return "Your WHIP token has hidden characters. Copy it again.";
            case "Local recording path is required when Save a copy is on.":
                return "Enter a recording file in Settings under Advanced.";
            case "Local recording path must not include leading or trailing whitespace.":
                return "Remove the spaces at the start or end of the recording file name.";
            case "Local recording path contains invalid characters.":
                return "The recording file name has characters Windows can't use.";
            case "Recording path must end with .mp4.":
                return "The recording file name must end in .mp4.";
            case "Encoder must be one of Auto, NVENC, QSV, AMF, or Windows.":
                return "Choose an encoder in Settings under Advanced.";
            case StreamSessionController.AlreadyRunningMessage:
                return "PulseCast is already starting or running.";
            case "WindowsCapture requires an active CaptureSession (WGC + WASAPI).":
                return "Choose a screen or window to share.";
            case "Capture source closed or audio device lost.":
                return CaptureLost;
            case "Start was canceled.":
                return "Starting was canceled.";
            case "Start failed.":
                return "PulseCast couldn't start. Try again.";
            case "Primary destination failed.":
                return "The main output stopped working.";
            case "Primary republish failed.":
                return ReconnectFailed;
            case DiagnosticRedactor.SafeFailureCode:
                return "Something went wrong.";
        }

        if (text.StartsWith("SRT passphrase must be between ", StringComparison.Ordinal))
            return $"The passphrase must be {StreamConfigValidator.MinSrtPassphraseLength} to {StreamConfigValidator.MaxSrtPassphraseLength} characters long.";
        if (text.StartsWith("WHIP http://", StringComparison.Ordinal))
            return "Use a secure WHIP address that starts with https.";
        if (text.StartsWith("WHIP token cannot be sent over", StringComparison.Ordinal))
            return "A WHIP token needs a secure address that starts with https.";
        if (text == $"WHIP token must be at most {StreamConfigValidator.MaxWhipTokenLength} characters.")
            return "Your WHIP token is too long.";

        foreach (var protocol in new[] { "RTMP / RTMPS", "SRT", "WHIP" })
        {
            if (!text.StartsWith(protocol + " URL ", StringComparison.Ordinal)) continue;
            var rest = text[(protocol.Length + 5)..];
            var example = protocol switch
            {
                "SRT" => "srt",
                "WHIP" => "https",
                _ => "rtmp or rtmps"
            };
            return rest switch
            {
                "is required." => "Enter your server address to go live.",
                "must not include leading or trailing whitespace." or "must not contain whitespace." =>
                    "Remove the spaces from the server address.",
                "is not a valid absolute URI." or "must include a host." =>
                    $"Enter the full server address. It should start with {example}.",
                _ when rest.StartsWith("must use the", StringComparison.Ordinal) =>
                    $"The server address should start with {example}.",
                "must not include userinfo credentials." => "Remove the user name and password from the server address.",
                "must not include a fragment." => "Remove the # and everything after it from the server address.",
                "port must be between 1 and 65535." => "The port number in the server address must be between 1 and 65535.",
                _ => null
            };
        }

        if (text.StartsWith("RTMP connection to the server", StringComparison.Ordinal))
        {
            if (text.Contains("epublish failed:", StringComparison.Ordinal)) return ReconnectFailed;
            return text == FfmpegExitMessage.Describe(FfmpegExitMessage.Wsaeconnrefused)
                ? "The server refused the connection. Check the server address and your internet connection."
                : "Lost the connection to the server. Check your internet connection and stream key.";
        }

        if (text.StartsWith(ExitPrefix, StringComparison.Ordinal))
        {
            var code = text[ExitPrefix.Length..];
            var end = code.IndexOf(". ", StringComparison.Ordinal);
            code = (end >= 0 ? code[..end] : code).TrimEnd('.');
            return $"The video stopped unexpectedly. Check your settings and internet connection, then try again. (Error {code})";
        }

        if (text.StartsWith("FFmpeg was not found", StringComparison.Ordinal)) return RepairNeeded;
        if (text.StartsWith("FFmpeg encoder probe", StringComparison.Ordinal)
            || text.StartsWith("FFmpeg version probe", StringComparison.Ordinal)
            || text.StartsWith("Encoder selection failed", StringComparison.Ordinal)
            || text.Contains("not present in FFmpeg probe", StringComparison.Ordinal)
            || text == "Auto could not select any encoder.")
        {
            return VideoFailed;
        }

        var match = ExceptionPrefix.Match(text);
        if (match.Success)
        {
            var detail = text[match.Length..];
            var inner = detail.IndexOf(" -> ", StringComparison.Ordinal);
            if (inner >= 0) detail = detail[..inner];
            return detail.Length == 0 ? "Something went wrong." : Known(detail) ?? Unknown(match.Value[..^2], detail);
        }

        return Failure(text);
    }
}
