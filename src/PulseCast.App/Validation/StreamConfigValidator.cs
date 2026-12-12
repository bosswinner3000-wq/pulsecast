using System.Diagnostics.CodeAnalysis;
using PulseCast.App.Models;

namespace PulseCast.App.Validation;

public static class StreamConfigValidator
{
    public static readonly HashSet<string> AllowedEncoders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Auto", "NVENC", "QSV", "AMF", "x264"
    };

    public const int MinBitrateKbps = 500;
    public const int MaxBitrateKbps = 50000;

    public static bool TryValidate(StreamConfig config, [NotNullWhen(false)] out string? error)
    {
        error = ValidateUrl(config.ServerUrl);
        if (error is not null) return false;

        if (string.IsNullOrWhiteSpace(config.StreamKey))
        {
            error = "Stream Key is required.";
            return false;
        }

        if (config.StreamKey != config.StreamKey.Trim())
        {
            error = "Stream Key must not include leading or trailing whitespace.";
            return false;
        }

        error = ValidateEncoder(config.Encoder);
        if (error is not null) return false;

        error = ValidateBitrate(config.BitrateKbps);
        if (error is not null) return false;

        error = ValidateRecording(config);
        return error is null;
    }

    public static string? ValidateRecording(StreamConfig config)
    {
        if (!config.RecordLocally)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(config.LocalRecordingPath))
        {
            return "Local recording path is required when Save a copy is on.";
        }

        if (config.LocalRecordingPath != config.LocalRecordingPath.Trim())
        {
            return "Local recording path must not include leading or trailing whitespace.";
        }

        var invalid = Path.GetInvalidPathChars();
        if (config.LocalRecordingPath.IndexOfAny(invalid) >= 0)
        {
            return "Local recording path contains invalid characters.";
        }

        return null;
    }

    public static string? ValidateUrl(string? rawUrl)
    {
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            return "RTMP / RTMPS URL is required.";
        }

        if (rawUrl != rawUrl.Trim())
        {
            return "RTMP / RTMPS URL must not include leading or trailing whitespace.";
        }

        if (rawUrl.Any(char.IsWhiteSpace))
        {
            return "RTMP / RTMPS URL must not contain whitespace.";
        }

        if (!Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri))
        {
            return "RTMP / RTMPS URL is not a valid absolute URI.";
        }

        if (!string.Equals(uri.Scheme, "rtmp", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(uri.Scheme, "rtmps", StringComparison.OrdinalIgnoreCase))
        {
            return "RTMP / RTMPS URL must use the rtmp:// or rtmps:// scheme.";
        }

        if (string.IsNullOrWhiteSpace(uri.Host))
        {
            return "RTMP / RTMPS URL must include a host.";
        }

        if (uri.UserInfo.Length > 0)
        {
            return "RTMP / RTMPS URL must not include userinfo credentials.";
        }

        if (!string.IsNullOrEmpty(uri.Fragment))
        {
            return "RTMP / RTMPS URL must not include a fragment.";
        }

        if (uri.IsDefaultPort)
        {
            return null;
        }

        if (uri.Port is < 1 or > 65535)
        {
            return "RTMP / RTMPS URL port must be between 1 and 65535.";
        }

        return null;
    }

    public static string? ValidateEncoder(string? encoder)
    {
        if (string.IsNullOrWhiteSpace(encoder) || !AllowedEncoders.Contains(encoder.Trim()))
        {
            return "Encoder must be one of Auto, NVENC, QSV, AMF, or x264.";
        }

        return null;
    }

    public static string? ValidateBitrate(int bitrateKbps)
    {
        if (bitrateKbps is < MinBitrateKbps or > MaxBitrateKbps)
        {
            return $"Bitrate must be between {MinBitrateKbps} and {MaxBitrateKbps} kbps.";
        }

        return null;
    }

    /// <summary>
    /// Joins a validated server URL with a stream key using provider-compatible path rules.
    /// The key is URI-escaped as a single path segment; query strings on the server URL are preserved.
    /// </summary>
    public static string JoinDestination(string serverUrl, string streamKey)
    {
        if (string.IsNullOrWhiteSpace(serverUrl))
        {
            throw new ArgumentException("Server URL is required.", nameof(serverUrl));
        }

        if (string.IsNullOrWhiteSpace(streamKey))
        {
            throw new ArgumentException("Stream key is required.", nameof(streamKey));
        }

        var uri = new Uri(serverUrl, UriKind.Absolute);
        var escapedKey = Uri.EscapeDataString(streamKey);
        var builder = new UriBuilder(uri) { Fragment = string.Empty };
        var basePath = builder.Path.TrimEnd('/');
        builder.Path = string.IsNullOrEmpty(basePath) ? "/" + escapedKey : basePath + "/" + escapedKey;
        return builder.Uri.AbsoluteUri;
    }
}
