namespace PulseCast.App.Services;

/// <summary>
/// Milestone 5.1 output choices. Platform / record-to-PC first; protocol names are secondary.
/// </summary>
public static class OutputDestination
{
    public const string Twitch = "Twitch";
    public const string YouTube = "YouTube";
    public const string RecordToThisPc = "Record to this PC";
    public const string LocalTest = "Local test (MediaMTX)";
    public const string CustomRtmp = "Other platform";
    private const string LegacyCustomRtmp = "Custom RTMP / RTMPS";
    public const string CustomSrt = "Custom SRT";
    public const string CustomWhip = "Custom WHIP";

    public const string OtherPlatformHint = "Paste the server address from your streaming platform.";

    /// <summary>Maps the name older versions saved to the current one.</summary>
    public static string NormalizeSaved(string destination) =>
        string.Equals(destination?.Trim(), LegacyCustomRtmp, StringComparison.OrdinalIgnoreCase)
            ? CustomRtmp
            : destination!;

    /// <summary>True when the address is one PulseCast fills in for a listed destination.</summary>
    public static bool IsPresetServerUrl(string? serverUrl)
    {
        var url = serverUrl?.Trim();
        return !string.IsNullOrEmpty(url) &&
            All.Any(d => SuggestedServerUrl(d) is { } preset && MatchesPreset(preset, url));
    }

    // Scheme and host ignore case; the path does not.
    private static bool MatchesPreset(string preset, string url)
    {
        var pathStart = preset.IndexOf('/', preset.IndexOf("://", StringComparison.Ordinal) + 3);
        if (pathStart < 0) pathStart = preset.Length;
        return url.Length == preset.Length &&
            url.AsSpan(0, pathStart).Equals(preset.AsSpan(0, pathStart), StringComparison.OrdinalIgnoreCase) &&
            url.AsSpan(pathStart).SequenceEqual(preset.AsSpan(pathStart));
    }

    /// <summary>Primary picker order — platforms and local record before protocol customs.</summary>
    public static readonly string[] All =
    [
        Twitch,
        YouTube,
        RecordToThisPc,
        LocalTest,
        CustomRtmp,
        CustomSrt,
        CustomWhip
    ];

    public const string NonRtmpReceiverHonesty =
        "SRT and WHIP publishing is wired. A live receiver check is still needed before treating those destinations as proven.";

    public static string? SuggestedServerUrl(string? destination) =>
        destination?.Trim() switch
        {
            Twitch => "rtmps://ingest.global-contribute.live-video.net/app",
            YouTube => "rtmps://a.rtmps.youtube.com/live2",
            LocalTest => "rtmp://localhost/live",
            CustomSrt => "srt://127.0.0.1:9000",
            CustomWhip => "https://example.com/whip",
            _ => null
        };

    public static OutputProtocol ResolveProtocol(string? destination) =>
        destination?.Trim() switch
        {
            CustomSrt => OutputProtocol.Srt,
            CustomWhip => OutputProtocol.Whip,
            RecordToThisPc => OutputProtocol.LocalFile,
            _ => OutputProtocol.Rtmp
        };

    public static string ProtocolLabel(string? destination) =>
        ResolveProtocol(destination) switch
        {
            OutputProtocol.Srt => "SRT",
            OutputProtocol.Whip => "WHIP",
            OutputProtocol.LocalFile => "Local file",
            _ => destination is Twitch or YouTube ? "RTMPS" : "RTMP / RTMPS"
        };

    public static string InferFromServerUrl(string? serverUrl)
    {
        if (string.IsNullOrWhiteSpace(serverUrl) ||
            !Uri.TryCreate(serverUrl.Trim(), UriKind.Absolute, out var uri))
        {
            return CustomRtmp;
        }

        if (string.Equals(uri.Scheme, "srt", StringComparison.OrdinalIgnoreCase))
        {
            return CustomSrt;
        }

        if (string.Equals(uri.Scheme, "whip", StringComparison.OrdinalIgnoreCase) ||
            (string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase) &&
             uri.AbsolutePath.Contains("whip", StringComparison.OrdinalIgnoreCase)))
        {
            return CustomWhip;
        }

        var host = uri.Host;
        if (host.Contains("twitch.tv", StringComparison.OrdinalIgnoreCase) ||
            host.Contains("live-video.net", StringComparison.OrdinalIgnoreCase))
        {
            return Twitch;
        }

        if (host.Contains("youtube.com", StringComparison.OrdinalIgnoreCase) ||
            host.Contains("youtu.be", StringComparison.OrdinalIgnoreCase))
        {
            return YouTube;
        }

        if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(host, "127.0.0.1", StringComparison.OrdinalIgnoreCase))
        {
            return LocalTest;
        }

        return CustomRtmp;
    }

    public static bool IsRecordOnly(string? destination) =>
        string.Equals(destination?.Trim(), RecordToThisPc, StringComparison.Ordinal);

    public static string ToPlatform(string? destination) =>
        destination?.Trim() switch
        {
            Twitch => StreamingPlatform.Twitch,
            YouTube => StreamingPlatform.YouTube,
            LocalTest => StreamingPlatform.LocalTest,
            _ => StreamingPlatform.Custom
        };

    public static string FromPlatform(string? platform, string? serverUrl)
    {
        var inferred = InferFromServerUrl(serverUrl);
        if (inferred is CustomSrt or CustomWhip)
        {
            return inferred;
        }

        if (string.IsNullOrWhiteSpace(platform))
        {
            return inferred;
        }

        return platform.Trim() switch
        {
            StreamingPlatform.Twitch => Twitch,
            StreamingPlatform.YouTube => YouTube,
            StreamingPlatform.LocalTest => LocalTest,
            _ => CustomRtmp
        };
    }
}

public enum OutputProtocol
{
    Rtmp,
    Srt,
    Whip,
    LocalFile
}
