using PulseCast.App.Capture;
using PulseCast.App.Models;
using PulseCast.App.Validation;

namespace PulseCast.App.Services;

public static class FfmpegCommandBuilder
{
    public static IReadOnlyList<string> BuildArgumentList(StreamConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        string encoder;
        string? preset;
        if (!string.IsNullOrWhiteSpace(config.ResolvedFfmpegEncoder))
        {
            encoder = config.ResolvedFfmpegEncoder.Trim();
            preset = string.Equals(encoder, "libx264", StringComparison.OrdinalIgnoreCase) ? "veryfast" : null;
        }
        else
        {
            (encoder, preset) = config.Encoder.Trim().ToLowerInvariant() switch
            {
                "nvenc" => ("h264_nvenc", (string?)null),
                "qsv" => ("h264_qsv", (string?)null),
                "amf" => ("h264_amf", (string?)null),
                // Auto should be resolved by StreamService before launch; treat as x264 if it slips through.
                "auto" => ("libx264", "veryfast"),
                _ => ("libx264", "veryfast")
            };
        }

        var destination = StreamConfigValidator.JoinDestination(config.ServerUrl, config.StreamKey);
        // -nostdin is intentionally omitted: stdin stays open so Stop can send graceful 'q'.
        // -progress pipe:1 + -nostats emit machine-readable blocks on stdout for the drain parser.
        var args = new List<string>
        {
            "-hide_banner",
            "-loglevel", "error",
            "-nostats",
            "-progress", "pipe:1"
        };

        if (config.InputKind == CaptureInputKind.WindowsCapture)
        {
            AppendCaptureInputs(args, config);
        }
        else
        {
            args.Add("-re");
            args.Add("-f");
            args.Add("lavfi");
            args.Add("-i");
            args.Add("testsrc2=size=1280x720:rate=30");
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
        args.Add("aac");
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

        AppendTlsVerifyFlags(args, config, destination);

        args.Add("-f");
        args.Add("flv");
        args.Add(destination);

        if (config.RecordLocally)
        {
            if (string.IsNullOrWhiteSpace(config.LocalRecordingPath))
            {
                throw new InvalidOperationException("RecordLocally requires LocalRecordingPath.");
            }

            // Second output shares the same encoded A/V. Couples failures with publish for now
            // (honest vs independent dual-pipeline); independence is a later output milestone.
            args.Add("-f");
            args.Add("mp4");
            args.Add("-movflags");
            args.Add("+faststart");
            args.Add(config.LocalRecordingPath);
        }

        return args;
    }

    /// <summary>
    /// Wire the 1.2 operator RTMPS proof into the product for <c>rtmps://</c> destinations:
    /// <c>-tls_verify 1</c>, optional <c>-ca_file</c>, and <c>-verifyhost</c> from the URL host.
    /// </summary>
    private static void AppendTlsVerifyFlags(List<string> args, StreamConfig config, string destination)
    {
        if (!config.TlsVerify)
        {
            return;
        }

        if (!Uri.TryCreate(destination, UriKind.Absolute, out var uri) ||
            !string.Equals(uri.Scheme, "rtmps", StringComparison.OrdinalIgnoreCase))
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

        if (!string.IsNullOrWhiteSpace(uri.Host))
        {
            args.Add("-verifyhost");
            args.Add(uri.Host);
        }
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
