using System.Diagnostics;

namespace PulseCast.AvSkew;

/// <summary>
/// Extracts gray8 frame means + mono s16le RMS windows from a receiver recording via ffmpeg.
/// Streams stdout in fixed-size chunks so a 60-minute soak does not buffer the full decode.
/// Requires ffmpeg on PATH (same discovery policy as product: caller supplies path).
/// </summary>
public static class FfmpegMediaExtract
{
    public static async Task<(double[] LumaMeans, double Fps, double[] Energy, double WindowSec)>
        ExtractSeriesAsync(
            string ffmpegPath,
            string mediaPath,
            int width = 160,
            int height = 90,
            int sampleRate = 48000,
            CancellationToken ct = default)
    {
        if (!File.Exists(mediaPath))
        {
            throw new FileNotFoundException("Recording not found.", mediaPath);
        }

        const double fps = 30.0;
        const double windowSec = 0.01;

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var token = linked.Token;
        var lumaTask = StreamGrayMeansAsync(
            ffmpegPath,
            $"-hide_banner -loglevel error -i \"{mediaPath}\" -an -vf \"fps=30,scale={width}:{height},format=gray\" -f rawvideo -",
            width,
            height,
            token);
        var energyTask = StreamPcmRmsAsync(
            ffmpegPath,
            $"-hide_banner -loglevel error -i \"{mediaPath}\" -vn -ac 1 -ar {sampleRate} -f s16le -",
            sampleRate,
            windowSec,
            token);

        // Cancel as soon as either side faults/cancels — Task.WhenAll alone waits for both.
        static void CancelOnFailure(Task task, CancellationTokenSource cts)
        {
            if (task.IsFaulted || task.IsCanceled)
            {
                cts.Cancel();
            }
        }

        _ = lumaTask.ContinueWith(
            t => CancelOnFailure(t, linked),
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
        _ = energyTask.ContinueWith(
            t => CancelOnFailure(t, linked),
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);

        try
        {
            await Task.WhenAll(lumaTask, energyTask).ConfigureAwait(false);
        }
        catch
        {
            linked.Cancel();
            throw;
        }

        return (await lumaTask.ConfigureAwait(false), fps, await energyTask.ConfigureAwait(false), windowSec);
    }

    public static async Task<SkewReport> AnalyzeRecordingAsync(
        string ffmpegPath,
        string mediaPath,
        SkewTargets? targets = null,
        string mode = "av-sync-60min",
        CancellationToken ct = default)
    {
        var (luma, fps, energy, windowSec) = await ExtractSeriesAsync(ffmpegPath, mediaPath, ct: ct).ConfigureAwait(false);
        return RecordingAnalyzer.AnalyzeSeries(luma, fps, energy, windowSec, targets, mode: mode);
    }

    private static async Task<double[]> StreamGrayMeansAsync(
        string ffmpegPath,
        string args,
        int width,
        int height,
        CancellationToken ct)
    {
        var frameBytes = width * height;
        if (frameBytes <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width));
        }

        using var proc = StartFfmpeg(ffmpegPath, args);
        try
        {
            var means = new List<double>();
            var buf = new byte[frameBytes];
            var stderrTask = proc.StandardError.ReadToEndAsync(ct);
            var stream = proc.StandardOutput.BaseStream;
            var filled = 0;

            while (true)
            {
                var n = await stream.ReadAsync(buf.AsMemory(filled, frameBytes - filled), ct).ConfigureAwait(false);
                if (n == 0)
                {
                    break;
                }

                filled += n;
                if (filled < frameBytes)
                {
                    continue;
                }

                long sum = 0;
                for (var i = 0; i < frameBytes; i++)
                {
                    sum += buf[i];
                }

                means.Add(sum / (255.0 * frameBytes));
                filled = 0;
            }

            await EnsureFfmpegOkAsync(proc, stderrTask, ct).ConfigureAwait(false);
            return means.ToArray();
        }
        finally
        {
            KillIfRunning(proc);
        }
    }

    private static async Task<double[]> StreamPcmRmsAsync(
        string ffmpegPath,
        string args,
        int sampleRate,
        double windowSec,
        CancellationToken ct)
    {
        if (sampleRate <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleRate));
        }

        if (windowSec <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(windowSec));
        }

        var samplesPerWindow = Math.Max(1, (int)Math.Round(sampleRate * windowSec));
        var windowBytes = samplesPerWindow * 2;

        using var proc = StartFfmpeg(ffmpegPath, args);
        try
        {
            var energy = new List<double>();
            var buf = new byte[windowBytes];
            var stderrTask = proc.StandardError.ReadToEndAsync(ct);
            var stream = proc.StandardOutput.BaseStream;
            var filled = 0;

            while (true)
            {
                var n = await stream.ReadAsync(buf.AsMemory(filled, windowBytes - filled), ct).ConfigureAwait(false);
                if (n == 0)
                {
                    break;
                }

                filled += n;
                if (filled < windowBytes)
                {
                    continue;
                }

                double sumSq = 0;
                for (var i = 0; i < samplesPerWindow; i++)
                {
                    var offset = i * 2;
                    short s = (short)(buf[offset] | (buf[offset + 1] << 8));
                    var norm = s / 32768.0;
                    sumSq += norm * norm;
                }

                energy.Add(Math.Sqrt(sumSq / samplesPerWindow));
                filled = 0;
            }

            await EnsureFfmpegOkAsync(proc, stderrTask, ct).ConfigureAwait(false);
            return energy.ToArray();
        }
        finally
        {
            KillIfRunning(proc);
        }
    }

    private static Process StartFfmpeg(string ffmpegPath, string args)
    {
        var psi = new ProcessStartInfo
        {
            FileName = ffmpegPath,
            Arguments = args,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        return Process.Start(psi) ?? throw new InvalidOperationException("Failed to start ffmpeg.");
    }

    private static async Task EnsureFfmpegOkAsync(Process proc, Task<string> stderrTask, CancellationToken ct)
    {
        var stderr = await stderrTask.ConfigureAwait(false);
        await proc.WaitForExitAsync(ct).ConfigureAwait(false);
        if (proc.ExitCode != 0)
        {
            throw new InvalidOperationException($"ffmpeg failed ({proc.ExitCode}): {stderr}");
        }
    }

    private static void KillIfRunning(Process proc)
    {
        try
        {
            if (!proc.HasExited)
            {
                proc.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
            // Already exited / never started.
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // Race: process exited between HasExited and Kill.
        }
    }
}
