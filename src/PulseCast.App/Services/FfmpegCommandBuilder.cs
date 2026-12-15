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

        var (encoder, preset) = ResolveEncoder(config);
        var protocol = config.Protocol;
        var recordOnly = config.IsRecordOnly;
        var recordWithPublish = config.RecordLocally && !recordOnly;

        // -nostdin is intentionally omitted: stdin stays open so Stop can send graceful 'q'.
        // -y is required with that open stdin. Without it, a second session (or reconnect)
        // that hits an existing MP4 makes FFmpeg prompt "Overwrite?" and hang on stdin.
        // -progress pipe:1 + -nostats emit machine-readable blocks on stdout for the drain parser.
        var args = new List<string>
        {
            "-y",
            "-hide_banner",
            "-loglevel", "error",
            "-nostats",
            "-progress", "pipe:1"
        };

        if (protocol == OutputProtocol.Whip &&
            !recordOnly &&
            !string.IsNullOrWhiteSpace(config.StreamKey))
        {
            args.Add("-headers");
            args.Add("Authorization: Bearer " + config.StreamKey.Trim() + "\r\n");
        }

        if (config.InputKind == CaptureInputKind.WindowsCapture)
        {
            AppendCaptureInputs(args, config);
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

        if (preset is not null)
        {
            args.Add("-preset");
            args.Add(preset);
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
            AppendPublishOutput(args, protocol, destination);
            return args;
        }

        if (string.IsNullOrWhiteSpace(config.LocalRecordingPath))
        {
            throw new InvalidOperationException("RecordLocally requires LocalRecordingPath.");
        }

        // One encode, two muxers. Codec options stay on the parent so both slaves share packets.
        args.Add("-f");
        args.Add("tee");
        args.Add(BuildRecordingTeeSpec(config, destination, protocol));
        return args;
    }

    /// <summary>
    /// Tee slave list: publish muxer plus a local MP4. <c>onfail=abort</c> keeps publish and
    /// the local copy coupled (one failure stops both).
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

        var publishSlave = protocol switch
        {
            OutputProtocol.Srt => "[f=mpegts:onfail=abort]" + NormalizeTeeTarget(destination),
            OutputProtocol.Whip => "[f=whip:onfail=abort]" + NormalizeTeeTarget(destination),
            _ => "[f=flv:onfail=abort]" + NormalizeTeeTarget(destination)
        };
        var mp4Slave = "[f=mp4:movflags=+faststart:onfail=abort]" + NormalizeTeeTarget(config.LocalRecordingPath);
        return publishSlave + "|" + mp4Slave;
    }

    internal static (string EncoderId, string? Preset) ResolveEncoder(StreamConfig config)
    {
        if (!string.IsNullOrWhiteSpace(config.ResolvedFfmpegEncoder))
        {
            var id = config.ResolvedFfmpegEncoder.Trim();
            return id.Equals("libx264", StringComparison.OrdinalIgnoreCase)
                ? (id, "veryfast")
                : (id, null);
        }

        return config.Encoder.Trim().ToLowerInvariant() switch
        {
            "nvenc" => ("h264_nvenc", null),
            "qsv" => ("h264_qsv", null),
            "amf" => ("h264_amf", null),
            "auto" => ("libx264", "veryfast"), // without a probe, Auto must not invent HW
            _ => ("libx264", "veryfast")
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
    /// Tee parses the whole slave string with backslash escapes and '|' separators
    /// (<c>av_get_token</c>). Forward slashes keep Windows paths intact.
    /// </summary>
    internal static string NormalizeTeeTarget(string target)
    {
        var normalized = target.Replace('\\', '/');
        var builder = new StringBuilder(normalized.Length);
        foreach (var c in normalized)
        {
            if (c is '|' or '\\')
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

    private static void AppendCaptureInputs(List<string> args, StreamConfig config)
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
        args.Add("scale=trunc(iw/2)*2:trunc(ih/2)*2");
        args.Add("-af");
        args.Add("aresample=async=1:first_pts=0");
    }

    /// <summary>
    /// Compatibility helper used only for redacted diagnostics; never pass to a shell.
    /// </summary>
    public static string BuildDiagnosticSummary(StreamConfig config)
    {
        var args = BuildArgumentList(config);
        var joined = string.Join(' ', args.Select(QuoteIfNeeded));
        return DiagnosticRedactor.Redact(joined, config.StreamKey);
    }

    private static string QuoteIfNeeded(string token)
        => token.Contains(' ', StringComparison.Ordinal) ? $"\"{token}\"" : token;
}
