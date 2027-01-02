using System.Diagnostics.CodeAnalysis;
using PulseCast.App.Models;
using PulseCast.App.Services;

namespace PulseCast.App.Validation;

public static class StreamConfigValidator
{
    public static readonly HashSet<string> AllowedEncoders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Auto", "NVENC", "QSV", "AMF", "Windows"
    };

    public const int MinBitrateKbps = 500;
    public const int MaxBitrateKbps = 50000;
    public const int MinSrtPassphraseLength = 10;
    public const int MaxSrtPassphraseLength = 79;
    public const int MaxWhipTokenLength = 4096;

    public static bool TryValidate(StreamConfig config, [NotNullWhen(false)] out string? error)
    {
        if (config.IsRecordOnly || config.RecordLocally)
        {
            error = ValidateRecording(config);
            if (error is not null) return false;
        }

        if (config.IsRecordOnly)
        {
            error = ValidateEncoder(config.Encoder);
            if (error is not null) return false;

            error = ValidateBitrate(config.BitrateKbps);
            if (error is not null) return false;

            error = ValidateAlsoSendTo(config);
            if (error is not null) return false;

            error = ValidateReplayStudioHotkeys(config);
            return error is null;
        }

        error = ValidateUrl(config.ServerUrl, config.Protocol)
                ?? SrtEncryption.Validate(
                    config.ServerUrl, config.SrtEncryptionRequired, config.AlsoSendTo, config.AlsoServerUrl);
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
            error = ValidateWhipToken(config.StreamKey, config.ServerUrl);
            if (error is not null) return false;
        }

        error = ValidateEncoder(config.Encoder);
        if (error is not null) return false;

        error = ValidateBitrate(config.BitrateKbps);
        if (error is not null) return false;

        error = ValidateAlsoSendTo(config);
        if (error is not null) return false;

        error = ValidateRecording(config);
        if (error is not null) return false;

        error = ValidateReplayStudioHotkeys(config);
        return error is null;
    }

    /// <summary>Milestone 5.3: reject invalid or reserved Advanced hotkeys.</summary>
    public static string? ValidateReplayStudioHotkeys(StreamConfig config)
    {
        var hotkeys = new StudioHotkeys
        {
            GoLive = string.IsNullOrWhiteSpace(config.HotkeyGoLive) ? "F9" : config.HotkeyGoLive.Trim(),
            Stop = string.IsNullOrWhiteSpace(config.HotkeyStop) ? "F10" : config.HotkeyStop.Trim(),
            Mute = string.IsNullOrWhiteSpace(config.HotkeyMute) ? "F8" : config.HotkeyMute.Trim(),
            LayoutSwitch = string.IsNullOrWhiteSpace(config.HotkeyLayoutSwitch) ? "F7" : config.HotkeyLayoutSwitch.Trim(),
            SaveReplay = string.IsNullOrWhiteSpace(config.HotkeySaveReplay) ? "F11" : config.HotkeySaveReplay.Trim(),
            Take = string.IsNullOrWhiteSpace(config.HotkeyTake) ? "F6" : config.HotkeyTake.Trim()
        };
        return StudioHotkeys.TryValidateSet(hotkeys, out var error) ? null : error;
    }

    /// <summary>Milestone 5.2: Also send to uses the same destination rules as primary when enabled.</summary>
    public static string? ValidateAlsoSendTo(StreamConfig config)
    {
        if (!config.HasAlsoSendTo)
        {
            return null;
        }

        if (VerticalRecording.IsSelected(config.AlsoSendTo))
        {
            // The vertical file name is generated when the session starts.
            return null;
        }

        var protocol = OutputDestination.ResolveProtocol(config.AlsoSendTo);
        var urlError = ValidateUrl(config.AlsoServerUrl, protocol)
                       ?? SrtEncryption.Validate(
                           config.AlsoServerUrl, config.AlsoSrtEncryptionRequired, config.Destination, config.ServerUrl);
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
            var tokenError = ValidateWhipToken(config.AlsoStreamKey, config.AlsoServerUrl);
            if (tokenError is not null)
            {
                return "Also send to: " + tokenError;
            }
        }

        return null;
    }

    public static string? ValidateRecording(StreamConfig config)
    {
        if (!config.RecordLocally && !config.IsRecordOnly)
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
        if (config.LocalRecordingPath.IndexOfAny(invalid) >= 0 || LocalRecordingPaths.HasInvalidName(config.LocalRecordingPath))
        {
            return "Local recording path contains invalid characters.";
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

        if (protocol == OutputProtocol.Whip &&
            string.Equals(uri.Scheme, "http", StringComparison.OrdinalIgnoreCase) &&
            !IsLocalWhipHost(uri.Host))
        {
            return "WHIP http:// URLs are allowed only for localhost.";
        }

        if (string.IsNullOrWhiteSpace(uri.Host))
        {
            return DestinationHostMessage(protocol);
        }

        if (uri.UserInfo.Length > 0)
        {
            return protocol switch
            {
                OutputProtocol.Srt => "SRT URL must not include userinfo credentials.",
                OutputProtocol.Whip => "WHIP URL must not include userinfo credentials.",
                _ => "RTMP / RTMPS URL must not include userinfo credentials."
            };
        }

        if (!string.IsNullOrEmpty(uri.Fragment))
        {
            return protocol switch
            {
                OutputProtocol.Srt => "SRT URL must not include a fragment.",
                OutputProtocol.Whip => "WHIP URL must not include a fragment.",
                _ => "RTMP / RTMPS URL must not include a fragment."
            };
        }

        if (protocol == OutputProtocol.Srt)
        {
            var passphraseError = ValidateSrtPassphraseQuery(uri, rawUrl);
            if (passphraseError is not null)
            {
                return passphraseError;
            }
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

    /// <summary>
    /// WHIP Bearer token rules shared by the primary and Also send to lanes.
    /// Empty is allowed for open endpoints. Errors never echo the token.
    /// </summary>
    public static string? ValidateWhipToken(string? token, string? serverUrl)
    {
        token ??= string.Empty;
        // Bearer token is optional for open WHIP endpoints; whitespace-only is still invalid.
        if (token.Length > 0 && token != token.Trim())
        {
            return "WHIP token must not include leading or trailing whitespace.";
        }

        if (token.Length > MaxWhipTokenLength)
        {
            return $"WHIP token must be at most {MaxWhipTokenLength} characters.";
        }

        if (token.Any(char.IsControl))
        {
            return "WHIP token must not contain control characters.";
        }

        if (token.Length > 0 &&
            Uri.TryCreate(serverUrl, UriKind.Absolute, out var whipUri) &&
            string.Equals(whipUri.Scheme, "http", StringComparison.OrdinalIgnoreCase))
        {
            return "WHIP token cannot be sent over plain http://.";
        }

        return null;
    }

    public static string? ValidateEncoder(string? encoder)
    {
        if (string.IsNullOrWhiteSpace(encoder) || !AllowedEncoders.Contains(encoder.Trim()))
        {
            return "Encoder must be one of Auto, NVENC, QSV, AMF, or Windows.";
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
            if (!string.IsNullOrWhiteSpace(streamKey) && !QueryHasKey(builder.Query, "streamid"))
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

        StreamKeyQuery.TrySplit(streamKey, out var keyName, out var keyQuery);
        var escapedKey = Uri.EscapeDataString(keyName);
        var rtmpBuilder = new UriBuilder(uri) { Fragment = string.Empty };
        if (keyQuery.Length > 0)
        {
            var existing = TrimQuery(rtmpBuilder.Query);
            var added = StreamKeyQuery.Encode(keyQuery);
            rtmpBuilder.Query = existing.Length > 0 ? existing + "&" + added : added;
        }

        var basePath = rtmpBuilder.Path.TrimEnd('/');
        rtmpBuilder.Path = string.IsNullOrEmpty(basePath) ? "/" + escapedKey : basePath + "/" + escapedKey;
        return rtmpBuilder.Uri.AbsoluteUri;
    }

    private static string? ValidateSrtPassphraseQuery(Uri uri, string rawUrl)
    {
        // Uri decodes some escapes, so check the spelling as typed.
        var at = rawUrl.IndexOf('?');
        if (at >= 0)
        {
            foreach (var pair in rawUrl[(at + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var raw = pair.Split('=')[0];
                if (raw != SrtEncryption.Key
                    && Uri.UnescapeDataString(raw).Equals(SrtEncryption.Key, StringComparison.OrdinalIgnoreCase))
                {
                    return SrtEncryption.SpellingMessage;
                }
            }
        }

        if (string.IsNullOrEmpty(uri.Query))
        {
            return null;
        }

        foreach (var pair in TrimQuery(uri.Query).Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = pair.IndexOf('=');
            var name = eq >= 0 ? pair[..eq] : pair;
            if (name != SrtEncryption.Key)
            {
                continue;
            }

            var value = eq >= 0 ? Uri.UnescapeDataString(pair[(eq + 1)..]) : string.Empty;
            if (value.Length is < MinSrtPassphraseLength or > MaxSrtPassphraseLength)
            {
                return $"SRT passphrase must be between {MinSrtPassphraseLength} and {MaxSrtPassphraseLength} characters.";
            }
        }

        return null;
    }

    private static string TrimQuery(string query) => query.StartsWith('?') ? query[1..] : query;

    private static bool QueryHasKey(string? query, string key)
    {
        if (string.IsNullOrEmpty(query))
        {
            return false;
        }

        foreach (var pair in TrimQuery(query).Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = pair.IndexOf('=');
            var name = eq >= 0 ? pair[..eq] : pair;
            if (string.Equals(Uri.UnescapeDataString(name), key, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsLocalWhipHost(string host) =>
        string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(host, "127.0.0.1", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(host, "::1", StringComparison.OrdinalIgnoreCase);

    private static bool IsAllowedScheme(string scheme, OutputProtocol protocol) =>
        protocol switch
        {
            OutputProtocol.Srt => string.Equals(scheme, "srt", StringComparison.OrdinalIgnoreCase),
            OutputProtocol.Whip =>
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
        OutputProtocol.Whip => "WHIP URL must use the https:// scheme, or http:// on localhost.",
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
