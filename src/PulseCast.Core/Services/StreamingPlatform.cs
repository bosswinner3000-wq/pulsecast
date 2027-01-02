namespace PulseCast.App.Services;

/// <summary>
/// Plain-language platform presets for first-run / Basic settings.
/// Raw URLs stay available behind Advanced.
/// </summary>
public static class StreamingPlatform
{
    public const string Custom = "Other platform";
    private const string LegacyCustom = "Custom";
    public const string Twitch = "Twitch";
    public const string YouTube = "YouTube";
    public const string LocalTest = "Local test (MediaMTX)";

    public static readonly string[] All =
    [
        Twitch,
        YouTube,
        LocalTest,
        Custom
    ];

    /// <summary>Maps the name older versions saved to the current one.</summary>
    public static string NormalizeSaved(string platform) =>
        string.Equals(platform?.Trim(), LegacyCustom, StringComparison.OrdinalIgnoreCase) ? Custom : platform!;

    /// <summary>
    /// Suggested ingest URL for a named platform (never includes a stream key).
    /// Twitch and YouTube use RTMPS (TLS on 443). Twitch's current default secure ingest is
    /// <c>url_template_secure</c> from ingest.twitch.tv; YouTube's recommended primary is
    /// <c>rtmps://a.rtmps.youtube.com/live2</c>. Local MediaMTX stays plain <c>rtmp://</c>
    /// because the bundled test receiver does not terminate TLS.
    /// </summary>
    public static string? SuggestedServerUrl(string platform) =>
        platform?.Trim() switch
        {
            Twitch => "rtmps://ingest.global-contribute.live-video.net/app",
            YouTube => "rtmps://a.rtmps.youtube.com/live2",
            LocalTest => "rtmp://localhost/live",
            _ => null
        };

    public static string InferFromServerUrl(string? serverUrl)
    {
        if (string.IsNullOrWhiteSpace(serverUrl) ||
            !Uri.TryCreate(serverUrl.Trim(), UriKind.Absolute, out var uri))
        {
            return Custom;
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

        return Custom;
    }
}
