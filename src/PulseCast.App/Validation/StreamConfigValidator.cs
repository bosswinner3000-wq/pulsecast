using System.Diagnostics.CodeAnalysis;
using PulseCast.App.Models;
using PulseCast.App.Services;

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
        if (config.IsRecordOnly || config.RecordLocally)
        {
            error = ValidateLocalRecordingPath(config);
            if (error is not null) return false;
        }

        if (config.IsRecordOnly)
        {
            error = ValidateEncoder(config.Encoder);
            if (error is not null) return false;

            error = ValidateBitrate(config.BitrateKbps);
            if (error is not null) return false;

            error = ValidateAlsoSendTo(config);
            return error is null;
        }

        error = ValidateUrl(config.ServerUrl, config.Protocol);
        if (error is not null) return false;

        if (config.Protocol is OutputProtocol.Rtmp or OutputProtocol.Srt)
        {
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
        }
        else if (config.Protocol == OutputProtocol.Whip)
        {
            // Bearer token is optional for open WHIP endpoints; whitespace-only is still invalid.
            if (config.StreamKey.Length > 0 && config.StreamKey != config.StreamKey.Trim())
            {
                error = "Stream Key must not include leading or trailing whitespace.";
                return false;
            }
        }

        error = ValidateEncoder(config.Encoder);
        if (error is not null) return false;

        error = ValidateBitrate(config.BitrateKbps);
        if (error is not null) return false;

        error = ValidateAlsoSendTo(config);
        return error is null;
    }

    /// <summary>Milestone 5.2: Also send to uses the same destination rules as primary when enabled.</summary>
    public static string? ValidateAlsoSendTo(StreamConfig config)
    {
        if (!config.HasAlsoSendTo)
        {
            return null;
        }

        if (OutputDestination.IsRecordOnly(config.AlsoSendTo))
        {
            return "Also send to does not support Record to this PC yet — pick a publish destination.";
        }

        var protocol = OutputDestination.ResolveProtocol(config.AlsoSendTo);
        var urlError = ValidateUrl(config.AlsoServerUrl, protocol);
        if (urlError is not null)
        {
            return "Also send to: " + urlError;
        }

        if (protocol is OutputProtocol.Rtmp or OutputProtocol.Srt)
        {
            if (string.IsNullOrWhiteSpace(config.AlsoStreamKey))
            {
                return "Also send to: Stream Key is required.";
            }

            if (config.AlsoStreamKey != config.AlsoStreamKey.Trim())
            {
                return "Also send to: Stream Key must not include leading or trailing whitespace.";
            }
        }
        else if (protocol == OutputProtocol.Whip)
        {
            if (config.AlsoStreamKey.Length > 0 && config.AlsoStreamKey != config.AlsoStreamKey.Trim())
            {
                return "Also send to: Stream Key must not include leading or trailing whitespace.";
            }
        }

        return null;
    }

    public static string? ValidateLocalRecordingPath(StreamConfig config)
    {
        if (!config.RecordLocally && !config.IsRecordOnly)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(config.LocalRecordingPath))
        {
            return "Save a copy needs a recording path.";
        }

        if (config.LocalRecordingPath != config.LocalRecordingPath.Trim())
        {
            return "Recording path must not include leading or trailing whitespace.";
        }

        var extension = Path.GetExtension(config.LocalRecordingPath);
        if (!string.Equals(extension, ".mp4", StringComparison.OrdinalIgnoreCase))
        {
            return "Recording path must end with .mp4.";
        }

        return null;
    }

    public static string? ValidateUrl(string? rawUrl)
        => ValidateUrl(rawUrl, OutputProtocol.Rtmp);

    public static string? ValidateUrl(string? rawUrl, OutputProtocol protocol)
    {
        if (protocol == OutputProtocol.LocalFile)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            return DestinationRequiredMessage(protocol);
        }

        if (rawUrl != rawUrl.Trim())
        {
            return DestinationWhitespaceMessage(protocol);
        }

        if (rawUrl.Any(char.IsWhiteSpace))
        {
            return DestinationInnerWhitespaceMessage(protocol);
        }

        if (!Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri))
        {
            return DestinationInvalidUriMessage(protocol);
        }

        if (!IsAllowedScheme(uri.Scheme, protocol))
        {
            return DestinationSchemeMessage(protocol);
        }

        if (string.IsNullOrWhiteSpace(uri.Host))
        {
            return DestinationHostMessage(protocol);
        }

        if (uri.UserInfo.Length > 0 && protocol == OutputProtocol.Rtmp)
        {
            return "RTMP / RTMPS URL must not include userinfo credentials.";
        }

        if (!string.IsNullOrEmpty(uri.Fragment) && protocol == OutputProtocol.Rtmp)
        {
            return "RTMP / RTMPS URL must not include a fragment.";
        }

        if (uri.IsDefaultPort)
        {
            return null;
        }

        if (uri.Port is < 1 or > 65535)
        {
            return DestinationPortMessage(protocol);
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
    /// RTMP: key is a path segment. SRT: key becomes streamid. WHIP: URL unchanged (Bearer separate).
    /// </summary>
    public static string JoinDestination(string serverUrl, string streamKey, OutputProtocol protocol = OutputProtocol.Rtmp)
    {
        if (protocol == OutputProtocol.LocalFile)
        {
            throw new InvalidOperationException("Local-file destinations do not join a publish URL.");
        }

        if (string.IsNullOrWhiteSpace(serverUrl))
        {
            throw new ArgumentException("Server URL is required.", nameof(serverUrl));
        }

        var uri = new Uri(serverUrl, UriKind.Absolute);
        if (protocol == OutputProtocol.Whip)
        {
            return uri.AbsoluteUri;
        }

        if (protocol == OutputProtocol.Srt)
        {
            var builder = new UriBuilder(uri) { Fragment = string.Empty };
            if (!string.IsNullOrWhiteSpace(streamKey))
            {
                var escaped = Uri.EscapeDataString(streamKey.Trim());
                var query = string.IsNullOrEmpty(builder.Query)
                    ? "streamid=" + escaped
                    : TrimQuery(builder.Query) + "&streamid=" + escaped;
                builder.Query = query;
            }

            return builder.Uri.AbsoluteUri;
        }

        if (string.IsNullOrWhiteSpace(streamKey))
        {
            throw new ArgumentException("Stream key is required.", nameof(streamKey));
        }

        var escapedKey = Uri.EscapeDataString(streamKey);
        var rtmpBuilder = new UriBuilder(uri) { Fragment = string.Empty };
        var basePath = rtmpBuilder.Path.TrimEnd('/');
        rtmpBuilder.Path = string.IsNullOrEmpty(basePath) ? "/" + escapedKey : basePath + "/" + escapedKey;
        return rtmpBuilder.Uri.AbsoluteUri;
    }

    private static string TrimQuery(string query) => query.StartsWith('?') ? query[1..] : query;

    private static bool IsAllowedScheme(string scheme, OutputProtocol protocol) =>
        protocol switch
        {
            OutputProtocol.Srt => string.Equals(scheme, "srt", StringComparison.OrdinalIgnoreCase),
            OutputProtocol.Whip =>
                string.Equals(scheme, "whip", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(scheme, "https", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(scheme, "http", StringComparison.OrdinalIgnoreCase),
            _ => string.Equals(scheme, "rtmp", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(scheme, "rtmps", StringComparison.OrdinalIgnoreCase)
        };

    private static string DestinationRequiredMessage(OutputProtocol protocol) => protocol switch
    {
        OutputProtocol.Srt => "SRT URL is required.",
        OutputProtocol.Whip => "WHIP URL is required.",
        _ => "RTMP / RTMPS URL is required."
    };

    private static string DestinationWhitespaceMessage(OutputProtocol protocol) => protocol switch
    {
        OutputProtocol.Srt => "SRT URL must not include leading or trailing whitespace.",
        OutputProtocol.Whip => "WHIP URL must not include leading or trailing whitespace.",
        _ => "RTMP / RTMPS URL must not include leading or trailing whitespace."
    };

    private static string DestinationInnerWhitespaceMessage(OutputProtocol protocol) => protocol switch
    {
        OutputProtocol.Srt => "SRT URL must not contain whitespace.",
        OutputProtocol.Whip => "WHIP URL must not contain whitespace.",
        _ => "RTMP / RTMPS URL must not contain whitespace."
    };

    private static string DestinationInvalidUriMessage(OutputProtocol protocol) => protocol switch
    {
        OutputProtocol.Srt => "SRT URL is not a valid absolute URI.",
        OutputProtocol.Whip => "WHIP URL is not a valid absolute URI.",
        _ => "RTMP / RTMPS URL is not a valid absolute URI."
    };

    private static string DestinationSchemeMessage(OutputProtocol protocol) => protocol switch
    {
        OutputProtocol.Srt => "SRT URL must use the srt:// scheme.",
        OutputProtocol.Whip => "WHIP URL must use the https://, http://, or whip:// scheme.",
        _ => "RTMP / RTMPS URL must use the rtmp:// or rtmps:// scheme."
    };

    private static string DestinationHostMessage(OutputProtocol protocol) => protocol switch
    {
        OutputProtocol.Srt => "SRT URL must include a host.",
        OutputProtocol.Whip => "WHIP URL must include a host.",
        _ => "RTMP / RTMPS URL must include a host."
    };

    private static string DestinationPortMessage(OutputProtocol protocol) => protocol switch
    {
        OutputProtocol.Srt => "SRT URL port must be between 1 and 65535.",
        OutputProtocol.Whip => "WHIP URL port must be between 1 and 65535.",
        _ => "RTMP / RTMPS URL port must be between 1 and 65535."
    };
}
