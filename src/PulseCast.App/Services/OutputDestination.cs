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
    public const string CustomRtmp = "Custom RTMP / RTMPS";
    public const string CustomSrt = "Custom SRT";
    public const string CustomWhip = "Custom WHIP";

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
        "SRT and WHIP destinations are wired in the publisher path; live receiver proof is PulseCast Dev soak evidence — not claimed green here.";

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
