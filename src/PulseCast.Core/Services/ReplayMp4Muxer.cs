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
    private const string TimeoutError = "FFmpeg timed out while writing the replay MP4.";
    private const string CancelledError = "Replay save was cancelled.";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);
    // Leaves time for the h264_mf retry if a hardware encoder hangs.
    private static readonly TimeSpan HardwareTimeout = TimeSpan.FromSeconds(20);

    /// <summary>The live stream keeps priority over writing a replay.</summary>
    internal const ProcessPriorityClass SavePriority = ProcessPriorityClass.BelowNormal;

    private readonly string? _ffmpegPath;

    public FfmpegReplayMp4Muxer(string? ffmpegPath = null)
    {
        _ffmpegPath = ffmpegPath;
    }

    /// <summary>Encoder id the live stream resolved, already proven on this PC.</summary>
    public Func<string?>? StreamEncoder { get; set; }

    /// <summary>Test hook that replaces running FFmpeg and returns an error or null.</summary>
    internal Func<IReadOnlyList<string>, string?>? RunForTests { get; set; }

    /// <summary>Test hook that sees the time limit of each encode.</summary>
    internal Action<TimeSpan>? BudgetForTests { get; set; }

    /// <summary>The stream's hardware encoder when it can take these frames, otherwise null.</summary>
    internal static string? ChooseHardwareEncoder(string? streamEncoder, IReadOnlyList<ReplayJpegFrame> frames)
    {
        if (streamEncoder is null || !FfmpegProbe.IsHardwareEncoderId(streamEncoder))
        {
            return null;
        }

        // Hardware encoders reject small frames.
        var first = frames[0];
        return Math.Min(first.Width, first.Height) >= 256 && Math.Max(first.Width, first.Height) >= 320
            ? streamEncoder.ToLowerInvariant()
            : null;
    }

    /// <summary>
    /// h264_mf can take nearly as long as the clip itself (26 s for 33 s on a laptop), so long
    /// clips get twice their length. Short clips keep the one-minute limit.
    /// </summary>
    internal static TimeSpan FallbackBudget(double clipSeconds) =>
        TimeSpan.FromSeconds(Math.Clamp(clipSeconds * 2, Timeout.TotalSeconds, ReplayBuffer.MaxSeconds * 2));

    public static IReadOnlyList<string> BuildArgumentList(string framesPattern, double frameRate, string outputPath)
        => BuildArgumentList(framesPattern, frameRate, outputPath, hardwareEncoder: null);

    public static IReadOnlyList<string> BuildArgumentList(
        string framesPattern, double frameRate, string outputPath, string? hardwareEncoder)
    {
        // h264_mf rejects very high frame rates.
        var fps = frameRate > 0 ? Math.Min(frameRate, 120.0) : 30.0;
        List<string> args =
        [
            "-y",
            "-hide_banner",
            "-loglevel", "error",
            "-f", "image2",
            "-framerate", fps.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture),
            "-i", framesPattern
        ];
        if (hardwareEncoder is null)
        {
            args.AddRange(
            [
                "-vf", "scale=trunc(iw/2)*2:trunc(ih/2)*2" + FfmpegCommandBuilder.MediaFoundationPad,
                "-c:v", EncoderLabels.FallbackFfmpegId,
                "-profile:v", FfmpegCommandBuilder.MediaFoundationHighProfile
            ]);
        }
        else
        {
            // JPEG frames are full range; hardware encoders expect limited-range NV12.
            args.AddRange(["-vf", "scale=trunc(iw/2)*2:trunc(ih/2)*2:out_range=tv", "-c:v", hardwareEncoder]);
        }

        args.AddRange(
        [
            // Without an explicit rate h264_mf falls back to a low default.
            "-b:v", "4000k",
            "-pix_fmt", hardwareEncoder is null ? "yuv420p" : "nv12",
            "-movflags", "+faststart",
            outputPath
        ]);
        return args;
    }

    public bool TryMux(IReadOnlyList<ReplayJpegFrame> frames, string outputPath, out string? error)
        => TryMux(frames, outputPath, static () => false, out error);

    public bool TryMux(
        IReadOnlyList<ReplayJpegFrame> frames, string outputPath, Func<bool> cancelled, out string? error)
    {
        if (frames.Count == 0)
        {
            error = "Replay buffer is empty — wait for content before saving.";
            return false;
        }

        var ffmpeg = string.Empty;
        if (RunForTests is null && !FfmpegLocator.TryResolve(_ffmpegPath, out ffmpeg))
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
                if (cancelled())
                {
                    error = CancelledError;
                    return false;
                }

                var name = Path.Combine(tempDir, $"frame_{i + 1:00000}.jpg");
                File.WriteAllBytes(name, frames[i].Jpeg);
            }

            var totalSeconds = frames.Sum(f => Math.Max(0, f.Duration.TotalSeconds));
            var fps = totalSeconds > 0 ? frames.Count / totalSeconds : 30.0;
            var pattern = Path.Combine(tempDir, "frame_%05d.jpg");

            error = null;
            var hardware = ChooseHardwareEncoder(StreamEncoder?.Invoke(), frames);
            if (hardware is not null)
            {
                // Longer clips get more time before a hardware encode counts as hung.
                var budget = TimeSpan.FromSeconds(Math.Clamp(totalSeconds / 2, HardwareTimeout.TotalSeconds, Timeout.TotalSeconds));
                error = Run(ffmpeg, BuildArgumentList(pattern, fps, outputPath, hardware), outputPath, budget, cancelled);
                if (error is not null)
                {
                    TryDelete(outputPath);
                }
            }

            if (hardware is null || (error is not null && error != CancelledError))
            {
                error = Run(ffmpeg, BuildArgumentList(pattern, fps, outputPath), outputPath, FallbackBudget(totalSeconds), cancelled);
            }

            if (error is not null)
            {
                TryDelete(outputPath);
                return false;
            }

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

    private string? Run(
        string ffmpeg, IReadOnlyList<string> args, string outputPath, TimeSpan timeout, Func<bool> cancelled)
    {
        if (cancelled())
        {
            return CancelledError;
        }

        BudgetForTests?.Invoke(timeout);
        if (RunForTests is not null)
        {
            return RunForTests(args);
        }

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
            return "Could not start FFmpeg to write the replay MP4.";
        }

        try { process.PriorityClass = SavePriority; }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception) { /* already exited or not allowed */ }

        var stderrTask = process.StandardError.ReadToEndAsync();
        var started = Stopwatch.GetTimestamp();
        while (!process.WaitForExit(100))
        {
            var stop = cancelled();
            if (stop || Stopwatch.GetElapsedTime(started) >= timeout)
            {
                try { process.Kill(entireProcessTree: true); } catch { /* ignore */ }
                try { stderrTask.GetAwaiter().GetResult(); } catch { /* ignore */ }
                // The output file stays locked until the process is gone.
                process.WaitForExit(5000);
                return stop ? CancelledError : TimeoutError;
            }
        }

        var stderr = string.Empty;
        try { stderr = stderrTask.GetAwaiter().GetResult(); } catch { /* stderr is diagnostic only */ }

        if (process.ExitCode != 0 || !File.Exists(outputPath) || new FileInfo(outputPath).Length < 32)
        {
            return DescribeFailure(stderr);
        }

        return LooksLikeMp4(outputPath) ? null : "Replay save did not produce a playable MP4 container.";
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
