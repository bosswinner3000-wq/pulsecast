using System.Text;
using PulseCast.App.Capture;
using PulseCast.App.Models;
using PulseCast.App.Validation;

namespace PulseCast.App.Services;

public static class FfmpegCommandBuilder
{
    public static IReadOnlyList<string> BuildArgumentList(StreamConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        var encoder = ResolveEncoder(config);
        var protocol = config.Protocol;
        var recordOnly = config.IsRecordOnly;
        var recordWithPublish = config.RecordLocally && !recordOnly;

        // -nostdin is intentionally omitted: stdin stays open so Stop can send graceful 'q'.
        // -y is kept with that open stdin, so FFmpeg never prompts "Overwrite?" and hangs.
        // StreamService picks a new file for every launch, so nothing is overwritten.
        // -progress pipe:1 + -nostats emit machine-readable blocks on stdout for the drain parser.
        var args = new List<string>
        {
            "-y",
            "-hide_banner",
            "-loglevel", "error",
            "-nostats",
            "-progress", "pipe:1"
        };

        if (config.InputKind == CaptureInputKind.WindowsCapture)
        {
            AppendCaptureInputs(args, config, IsMediaFoundation(encoder));
        }
        else
        {
            var size = ResolveSyntheticSize(config);
            args.Add("-re");
            args.Add("-f");
            args.Add("lavfi");
            args.Add("-i");
            args.Add($"testsrc2=size={size}:rate=30");
            args.Add("-f");
            args.Add("lavfi");
            args.Add("-i");
            args.Add("sine=frequency=1000:sample_rate=44100");
        }

        args.Add("-map");
        args.Add("0:v:0");
        args.Add("-map");
        args.Add("1:a:0");
        args.Add("-c:v");
        args.Add(encoder);

        if (IsMediaFoundation(encoder) && protocol != OutputProtocol.Whip)
        {
            // h264_mf defaults to Baseline. WHIP keeps that default for WebRTC compatibility.
            args.Add("-profile:v");
            args.Add(MediaFoundationHighProfile);
        }

        if (protocol == OutputProtocol.Whip)
        {
            // WHIP/WebRTC rejects H.264 B-frames (FFmpeg: "Unsupported B frames by RTC").
            args.Add("-bf");
            args.Add("0");
        }

        args.Add("-pix_fmt");
        args.Add("yuv420p");
        args.Add("-g");
        args.Add("60");
        args.Add("-b:v");
        args.Add($"{config.BitrateKbps}k");
        args.Add("-c:a");
        args.Add(protocol == OutputProtocol.Whip ? "libopus" : "aac");
        args.Add("-b:a");
        args.Add("128k");
        args.Add("-ar");
        args.Add(config.InputKind == CaptureInputKind.WindowsCapture
            ? AudioFormatConverter.TargetSampleRate.ToString()
            : "44100");
        args.Add("-ac");
        args.Add("2");
        if (config.InputKind != CaptureInputKind.WindowsCapture)
        {
            args.Add("-shortest");
        }

        if (recordOnly)
        {
            if (string.IsNullOrWhiteSpace(config.LocalRecordingPath))
            {
                throw new InvalidOperationException("Record to this PC requires LocalRecordingPath.");
            }

            args.Add("-f");
            args.Add("mp4");
            args.Add(config.LocalRecordingPath);
            return args;
        }

        var destination = StreamConfigValidator.JoinDestination(
            config.ServerUrl,
            config.StreamKey,
            protocol);

        if (!recordWithPublish)
        {
            if (protocol == OutputProtocol.Rtmp)
            {
                AppendTlsVerifyFlags(args, config, destination);
            }

            AppendWhipAuthorization(args, config);
            AppendPublishOutput(args, protocol, destination);
            return args;
        }

        if (string.IsNullOrWhiteSpace(config.LocalRecordingPath))
        {
            throw new InvalidOperationException("RecordLocally requires LocalRecordingPath.");
        }

        // One encode, two muxers. Codec options stay on the parent so both slaves share packets.
        // tee cannot auto-detect muxer needs such as global headers.
        if (protocol == OutputProtocol.Whip)
        {
            args.Add("-flags");
            args.Add("+global_header");
        }

        args.Add("-f");
        args.Add("tee");
        args.Add(BuildRecordingTeeSpec(config, destination, protocol));
        return args;
    }

    /// <summary>
    /// Tee slave list: publish muxer plus a local MP4. <c>onfail=abort</c> keeps publish and
    /// the local copy coupled (one failure stops both). RTMPS TLS options stay on the FLV slave.
    /// </summary>
    internal static string BuildRecordingTeeSpec(
        StreamConfig config,
        string destination,
        OutputProtocol protocol)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (string.IsNullOrWhiteSpace(config.LocalRecordingPath))
        {
            throw new InvalidOperationException("RecordLocally requires LocalRecordingPath.");
        }

        string publishSlave;
        if (protocol == OutputProtocol.Srt)
        {
            publishSlave = "[f=mpegts:onfail=abort]" + NormalizeTeeTarget(destination);
        }
        else if (protocol == OutputProtocol.Whip)
        {
            var whipOptions = new StringBuilder("f=whip:onfail=abort");
            if (TryGetWhipAuthorization(config, destination, out var token))
            {
                whipOptions.Append(":authorization=");
                whipOptions.Append(EscapeTeeOptionValue(token));
            }

            publishSlave = "[" + whipOptions + "]" + NormalizeTeeTarget(destination);
        }
        else
        {
            var flvOptions = new StringBuilder("f=flv:onfail=abort");
            AppendTeeTlsOptions(flvOptions, config, destination);
            publishSlave = "[" + flvOptions + "]" + NormalizeTeeTarget(destination);
        }

        var mp4Slave = "[f=mp4:movflags=+faststart:onfail=abort]" + NormalizeTeeTarget(config.LocalRecordingPath);
        return publishSlave + "|" + mp4Slave;
    }

    /// <summary>RTMP/RTMPS tee helper used by existing 1.5 tests.</summary>
    internal static string BuildRecordingTeeSpec(StreamConfig config, string destination)
        => BuildRecordingTeeSpec(config, destination, OutputProtocol.Rtmp);

    // h264_mf accepts only the numeric profile id.
    internal const string MediaFoundationHighProfile = "100";

    // h264_mf rejects very small frames.
    internal const string MediaFoundationPad = @",pad=max(iw\,64):max(ih\,64)";

    private static bool IsMediaFoundation(string encoder)
        => encoder.Equals(EncoderLabels.FallbackFfmpegId, StringComparison.OrdinalIgnoreCase);

    internal static string ResolveEncoder(StreamConfig config)
    {
        if (!string.IsNullOrWhiteSpace(config.ResolvedFfmpegEncoder))
        {
            var id = config.ResolvedFfmpegEncoder.Trim();
            // Retired encoder: LGPL FFmpeg builds do not include it.
            return id.Equals("libx264", StringComparison.OrdinalIgnoreCase)
                ? EncoderLabels.FallbackFfmpegId
                : id;
        }

        return config.Encoder.Trim().ToLowerInvariant() switch
        {
            "nvenc" => "h264_nvenc",
            "qsv" => "h264_qsv",
            "amf" => "h264_amf",
            _ => EncoderLabels.FallbackFfmpegId // without a probe, Auto must not invent HW
        };
    }

    private static void AppendPublishOutput(List<string> args, OutputProtocol protocol, string destination)
    {
        args.Add("-f");
        args.Add(protocol switch
        {
            OutputProtocol.Srt => "mpegts",
            OutputProtocol.Whip => "whip",
            _ => "flv"
        });
        args.Add(destination);
    }

    /// <summary>
    /// WHIP muxer Bearer token. Must be an output option after the inputs;
    /// <c>-headers</c> before lavfi/rawvideo fails with "Option headers not found".
    /// Never attach a token to a plain <c>http://</c> URL.
    /// </summary>
    private static void AppendWhipAuthorization(List<string> args, StreamConfig config)
    {
        if (!TryGetWhipAuthorization(config, config.ServerUrl, out var token))
        {
            return;
        }

        args.Add("-authorization");
        args.Add(token);
    }

    private static bool TryGetWhipAuthorization(StreamConfig config, string destination, out string token)
    {
        token = string.Empty;
        if (config.Protocol != OutputProtocol.Whip || string.IsNullOrWhiteSpace(config.StreamKey))
        {
            return false;
        }

        if (!Uri.TryCreate(destination, UriKind.Absolute, out var uri) ||
            !string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        token = config.StreamKey.Trim();
        return token.Length > 0;
    }

    /// <summary>
    /// Wire the 1.2 operator RTMPS proof into the product for <c>rtmps://</c> destinations:
    /// <c>-tls_verify 1</c>, optional <c>-ca_file</c>, and <c>-verifyhost</c> from the URL host.
    /// Used for the single FLV output. The tee path puts the same options on the FLV slave,
    /// because options before <c>-f tee</c> do not reach the RTMPS protocol.
    /// </summary>
    private static void AppendTlsVerifyFlags(List<string> args, StreamConfig config, string destination)
    {
        if (!TryGetRtmpsTls(config, destination, out var host))
        {
            return;
        }

        args.Add("-tls_verify");
        args.Add("1");

        if (!string.IsNullOrWhiteSpace(config.TlsCaFilePath))
        {
            args.Add("-ca_file");
            args.Add(config.TlsCaFilePath.Trim());
        }

        if (!string.IsNullOrWhiteSpace(host))
        {
            args.Add("-verifyhost");
            args.Add(host);
        }
    }

    private static void AppendTeeTlsOptions(StringBuilder options, StreamConfig config, string destination)
    {
        if (!TryGetRtmpsTls(config, destination, out var host))
        {
            return;
        }

        options.Append(":tls_verify=1");
        if (!string.IsNullOrWhiteSpace(config.TlsCaFilePath))
        {
            options.Append(":ca_file=");
            options.Append(EscapeTeeOptionValue(config.TlsCaFilePath.Trim().Replace('\\', '/')));
        }

        if (!string.IsNullOrWhiteSpace(host))
        {
            options.Append(":verifyhost=");
            options.Append(EscapeTeeOptionValue(host));
        }
    }

    private static bool TryGetRtmpsTls(StreamConfig config, string destination, out string host)
    {
        host = string.Empty;
        if (!config.TlsVerify)
        {
            return false;
        }

        if (!Uri.TryCreate(destination, UriKind.Absolute, out var uri) ||
            !string.Equals(uri.Scheme, "rtmps", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        host = uri.Host;
        return true;
    }

    /// <summary>
    /// Tee parses the whole slave string with backslash escapes and '|' separators
    /// (<c>av_get_token</c>). Forward slashes keep Windows paths intact.
    /// </summary>
    internal static string NormalizeTeeTarget(string target)
    {
        var normalized = target.Replace('\\', '/');
        var builder = new StringBuilder(normalized.Length);
        foreach (var c in normalized)
        {
            if (c is '|' or '\\' or '\'')
            {
                builder.Append('\\');
            }

            builder.Append(c);
        }

        return builder.ToString();
    }

    /// <summary>
    /// Synthetic (lavfi) size: vertical also-send-to lanes use portrait; primary stays 1280x720.
    /// </summary>
    internal static string ResolveSyntheticSize(StreamConfig config)
    {
        if (config.PublishCanvas == OutputCanvas.Vertical)
        {
            var width = config.CaptureWidth > 0 ? BgraScaler.EvenFloor(config.CaptureWidth) : 1080;
            var height = config.CaptureHeight > 0 ? BgraScaler.EvenFloor(config.CaptureHeight) : 1920;
            if (width >= height)
            {
                width = 1080;
                height = 1920;
            }

            return $"{width}x{height}";
        }

        return "1280x720";
    }

    /// <summary>
    /// Tee slave option values: <c>:</c> / <c>]</c> / <c>\</c> need two escape
    /// levels (<c>\\:</c>, <c>\\]</c>, <c>\\\\</c>) because <c>av_get_token</c>
    /// strips one backslash before slave-option parsing. <c>|</c> is only a
    /// slave separator at the first level, so it is escaped once as <c>\|</c>.
    /// Double-escaping <c>|</c> as <c>\\|</c> makes FFmpeg 8+ treat the leftover
    /// backslash as literal and split the slave on <c>|</c>.
    /// </summary>
    internal static string EscapeTeeOptionValue(string value)
    {
        var builder = new StringBuilder(value.Length * 2);
        foreach (var c in value)
        {
            if (c is '\\')
            {
                builder.Append('\\');
                builder.Append('\\');
                builder.Append('\\');
                builder.Append('\\');
            }
            else if (c is ':' or ']')
            {
                builder.Append('\\');
                builder.Append('\\');
                builder.Append(c);
            }
            else if (c is '|')
            {
                builder.Append('\\');
                builder.Append(c);
            }
            else
            {
                builder.Append(c);
            }
        }

        return builder.ToString();
    }

    private static void AppendCaptureInputs(List<string> args, StreamConfig config, bool mediaFoundation)
    {
        if (string.IsNullOrWhiteSpace(config.CaptureVideoPipePath) ||
            string.IsNullOrWhiteSpace(config.CaptureAudioPipePath))
        {
            throw new InvalidOperationException(
                "WindowsCapture requires CaptureVideoPipePath and CaptureAudioPipePath (CPU named-pipe bridge).");
        }

        if (config.CaptureWidth <= 0 || config.CaptureHeight <= 0)
        {
            throw new InvalidOperationException("WindowsCapture requires positive CaptureWidth/CaptureHeight.");
        }

        var fps = config.CaptureFrameRate > 0 ? config.CaptureFrameRate : 30.0;

        var width = BgraScaler.EvenFloor(config.CaptureWidth);
        var height = BgraScaler.EvenFloor(config.CaptureHeight);

        // Video: BGRA rawvideo from named pipe (CPU bridge — not zero-copy).
        // Prefer demuxer PTS from -framerate / -ar (+genpts). Wallclock PTS caused DTS>PTS on FLV.
        args.Add("-fflags");
        args.Add("+genpts");
        args.Add("-f");
        args.Add("rawvideo");
        args.Add("-pix_fmt");
        args.Add("bgra");
        args.Add("-s");
        args.Add($"{width}x{height}");
        args.Add("-framerate");
        args.Add(fps.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
        args.Add("-i");
        args.Add(config.CaptureVideoPipePath);

        // Audio: s16le stereo PCM from named pipe.
        args.Add("-f");
        args.Add("s16le");
        args.Add("-ar");
        args.Add(AudioFormatConverter.TargetSampleRate.ToString());
        args.Add("-ac");
        args.Add(AudioFormatConverter.TargetChannels.ToString());
        args.Add("-i");
        args.Add(config.CaptureAudioPipePath);

        // Ensure even yuv420p geometry and light async resample for drift.
        args.Add("-vf");
        args.Add(mediaFoundation && (width < 64 || height < 64)
            ? "scale=trunc(iw/2)*2:trunc(ih/2)*2" + MediaFoundationPad
            : "scale=trunc(iw/2)*2:trunc(ih/2)*2");
        args.Add("-af");
        args.Add("aresample=async=1:first_pts=0");
    }

    /// <summary>
    /// Compatibility helper used only for redacted diagnostics; never pass to a shell.
    /// </summary>
    public static string BuildDiagnosticSummary(StreamConfig config)
    {
        var args = BuildArgumentList(config);
        var joined = string.Join(' ', args.Select((arg, i) =>
            QuoteIfNeeded(i >= 2 && args[i - 2] == "-f" && args[i - 1] == "tee" ? WithoutTargetApostrophes(arg) : arg)));
        return DiagnosticRedactor.Redact(joined, SecretsFor(config));
    }

    internal static string?[] SecretsFor(StreamConfig config)
    {
        var secrets = new List<string?> { config.StreamKey, config.AlsoStreamKey };
        AddQuerySecrets(secrets, config.ServerUrl);
        AddQuerySecrets(secrets, config.AlsoServerUrl);
        return secrets.ToArray();
    }

    private static void AddQuerySecrets(List<string?> secrets, string? serverUrl)
    {
        if (!Uri.TryCreate(serverUrl, UriKind.Absolute, out var uri) ||
            string.IsNullOrEmpty(uri.Query))
        {
            return;
        }

        foreach (var pair in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = pair.IndexOf('=');
            if (eq <= 0)
            {
                continue;
            }

            var name = Uri.UnescapeDataString(pair[..eq]);
            if (name.Equals("passphrase", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("token", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("password", StringComparison.OrdinalIgnoreCase))
            {
                secrets.Add(Uri.UnescapeDataString(pair[(eq + 1)..]));
            }
        }
    }

    /// <summary>Redaction stops at an apostrophe. Option values are left exact so their secrets still match.</summary>
    private static string WithoutTargetApostrophes(string spec) =>
        System.Text.RegularExpressions.Regex.Replace(
            spec, @"(?<=(?<!\\)\])(?:\\.|[^\\|])*", target => target.Value.Replace("\\'", string.Empty));

    private static string QuoteIfNeeded(string token)
        => token.Contains(' ', StringComparison.Ordinal) ? $"\"{token}\"" : token;
}
