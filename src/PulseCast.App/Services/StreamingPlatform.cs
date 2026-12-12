namespace PulseCast.App.Services;

/// <summary>
/// Plain-language platform presets for first-run / Basic settings.
/// Raw URLs stay available behind Advanced.
/// </summary>
public static class StreamingPlatform
{
    public const string Custom = "Custom";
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

    /// <summary>Suggested ingest URL for a named platform (never includes a stream key).</summary>
    public static string? SuggestedServerUrl(string platform) =>
        platform?.Trim() switch
        {
            Twitch => "rtmp://live.twitch.tv/app",
            YouTube => "rtmp://a.rtmp.youtube.com/live2",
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
        if (host.Contains("twitch.tv", StringComparison.OrdinalIgnoreCase))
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
