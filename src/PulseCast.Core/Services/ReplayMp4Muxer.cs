using System.ComponentModel;
using System.Diagnostics;

namespace PulseCast.App.Services;

internal interface IReplayMp4Muxer
{
    bool TryMux(IReadOnlyList<ReplayJpegFrame> frames, string outputPath, out string? error);
}

internal readonly record struct ReplayJpegFrame(byte[] Jpeg, TimeSpan Duration, int Width, int Height);

/// <summary>Muxes buffered JPEG frames into a playable H.264 MP4 with FFmpeg.</summary>
internal sealed class FfmpegReplayMp4Muxer : IReplayMp4Muxer
{
    private readonly string? _ffmpegPath;

    public FfmpegReplayMp4Muxer(string? ffmpegPath = null)
    {
        _ffmpegPath = ffmpegPath;
    }

    public static IReadOnlyList<string> BuildArgumentList(string framesPattern, double frameRate, string outputPath)
    {
        // h264_mf rejects very high frame rates.
        var fps = frameRate > 0 ? Math.Min(frameRate, 120.0) : 30.0;
        return
        [
            "-y",
            "-hide_banner",
            "-loglevel", "error",
            "-f", "image2",
            "-framerate", fps.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture),
            "-i", framesPattern,
            "-vf", "scale=trunc(iw/2)*2:trunc(ih/2)*2" + FfmpegCommandBuilder.MediaFoundationPad,
            "-c:v", EncoderLabels.FallbackFfmpegId,
            "-profile:v", FfmpegCommandBuilder.MediaFoundationHighProfile,
            // Without an explicit rate h264_mf falls back to a low default.
            "-b:v", "4000k",
            "-pix_fmt", "yuv420p",
            "-movflags", "+faststart",
            outputPath
        ];
    }

    public bool TryMux(IReadOnlyList<ReplayJpegFrame> frames, string outputPath, out string? error)
    {
        if (frames.Count == 0)
        {
            error = "Replay buffer is empty — wait for content before saving.";
            return false;
        }

        if (!FfmpegLocator.TryResolve(_ffmpegPath, out var ffmpeg))
        {
            error = "FFmpeg was not found, so PulseCast cannot write a playable replay MP4.";
            return false;
        }

        var tempDir = Path.Combine(Path.GetTempPath(), "pulsecast-replay-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            for (var i = 0; i < frames.Count; i++)
            {
                var name = Path.Combine(tempDir, $"frame_{i + 1:00000}.jpg");
                File.WriteAllBytes(name, frames[i].Jpeg);
            }

            var totalSeconds = frames.Sum(f => Math.Max(0, f.Duration.TotalSeconds));
            var fps = totalSeconds > 0 ? frames.Count / totalSeconds : 30.0;
            var pattern = Path.Combine(tempDir, "frame_%05d.jpg");
            var args = BuildArgumentList(pattern, fps, outputPath);

            var startInfo = new ProcessStartInfo
            {
                FileName = ffmpeg,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
                RedirectStandardOutput = false
            };
            foreach (var arg in args)
            {
                startInfo.ArgumentList.Add(arg);
            }

            using var process = Process.Start(startInfo);
            if (process is null)
            {
                error = "Could not start FFmpeg to write the replay MP4.";
                TryDelete(outputPath);
                return false;
            }

            var stderrTask = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(60_000))
            {
                try { process.Kill(entireProcessTree: true); } catch { /* ignore */ }
                try { stderrTask.GetAwaiter().GetResult(); } catch { /* ignore */ }
                error = "FFmpeg timed out while writing the replay MP4.";
                TryDelete(outputPath);
                return false;
            }

            var stderr = string.Empty;
            try { stderr = stderrTask.GetAwaiter().GetResult(); } catch { /* stderr is diagnostic only */ }

            if (process.ExitCode != 0 || !File.Exists(outputPath) || new FileInfo(outputPath).Length < 32)
            {
                error = DescribeFailure(stderr);
                TryDelete(outputPath);
                return false;
            }

            if (!LooksLikeMp4(outputPath))
            {
                error = "Replay save did not produce a playable MP4 container.";
                TryDelete(outputPath);
                return false;
            }

            error = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or Win32Exception)
        {
            error = "Could not write the replay MP4.";
            TryDelete(outputPath);
            return false;
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { /* temp cleanup */ }
        }
    }

    internal static string DescribeFailure(string? stderr)
        => stderr is not null &&
           (stderr.Contains("could not find any MFT", StringComparison.OrdinalIgnoreCase) ||
            stderr.Contains("DLL mfplat.dll failed", StringComparison.OrdinalIgnoreCase) ||
            stderr.Contains("could not initialize MediaFoundation", StringComparison.OrdinalIgnoreCase) ||
            stderr.Contains("Unknown encoder", StringComparison.OrdinalIgnoreCase))
            ? "Could not save the replay. " + EncoderLabels.FallbackUnavailableHelp
            : "FFmpeg could not write a playable replay MP4.";

    internal static bool LooksLikeMp4(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            Span<byte> header = stackalloc byte[12];
            if (stream.Read(header) < 8)
            {
                return false;
            }

            return header[4] == (byte)'f'
                   && header[5] == (byte)'t'
                   && header[6] == (byte)'y'
                   && header[7] == (byte)'p';
        }
        catch
        {
            return false;
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Best-effort cleanup so a failed mux does not leave a garbage .mp4.
        }
    }
}
