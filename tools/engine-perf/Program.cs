using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace PulseCast.EnginePerf;

internal static class Program
{
    private const string Disclaimer =
        "CI numbers are for comparison between runs only. They do not represent performance on real laptop hardware.";

    private const string Method =
        "Synthetic 1920x1080 frames go through the real CapturePipeBridge video loop (compositing, overlays, preview, " +
        "StreamService output handling, CPU named pipe write) with pacing removed. Time per frame is the gap between " +
        "distinct output frames. Allocated memory is managed bytes per frame across the process. Input buffers are reused. " +
        "Screen capture, camera capture, UI drawing, audio, and FFmpeg encoding are excluded. " +
        "The camera case feeds one 1280x720 frame per screen frame into the default camera box.";

    private static readonly (string Name, bool Camera, bool Replay)[] Scenarios =
    [
        ("Screen only", false, false),
        ("Screen + camera overlay", true, false),
        ("Screen + replay buffer", false, true),
    ];

    private static async Task<int> Main(string[] args)
    {
        Environment.SetEnvironmentVariable("PULSECAST_CAMERA_BACKEND", "sim");
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;

        var outDir = args.Length > 0 ? args[0] : "artifacts/engine-perf";
        var seconds = args.Length > 1 ? double.Parse(args[1], CultureInfo.InvariantCulture) : 8.0;
        if (!(seconds > 0 && seconds <= 60))
        {
            Console.Error.WriteLine("Seconds per scenario must be above 0 and at most 60.");
            return 2;
        }
        var measure = TimeSpan.FromSeconds(seconds);
        var warmup = TimeSpan.FromSeconds(Math.Min(1.5, seconds / 2));
        Directory.CreateDirectory(outDir);

        var screen = Frames.Screen();
        var camera = Frames.Camera();
        // Warm the JIT and GC once so the first scenario is not penalised.
        try
        {
            using var cts = new CancellationTokenSource(warmup + TimeSpan.FromSeconds(10));
            await RunAsync("Warm-up", true, false, screen, camera, warmup, TimeSpan.Zero, cts.Token);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Warm-up: {ex.Message}");
        }

        var results = new List<ScenarioResult>();
        foreach (var (name, useCamera, useReplay) in Scenarios)
        {
            try
            {
                using var cts = new CancellationTokenSource(warmup + measure + TimeSpan.FromSeconds(10));
                results.Add(await RunAsync(name, useCamera, useReplay, screen, camera, warmup, measure, cts.Token));
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"{name}: {ex}");
                results.Add(new ScenarioResult(name, 0, 0, 0, 0, null, ex.GetType().Name + ": " + ex.Message));
            }
        }

        var report = new
        {
            schemaVersion = 1,
            disclaimer = Disclaimer,
            method = Method,
            commit = Environment.GetEnvironmentVariable("ENGINE_PERF_COMMIT") ?? Environment.GetEnvironmentVariable("GITHUB_SHA"),
            runtime = RuntimeInformation.FrameworkDescription,
            os = RuntimeInformation.OSDescription,
            logicalProcessors = Environment.ProcessorCount,
            secondsPerScenario = seconds,
            scenarios = results,
        };
        var json = JsonSerializer.Serialize(report, new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        });
        await File.WriteAllTextAsync(Path.Combine(outDir, "engine-perf.json"), json);

        var summary = Summarize(results);
        await File.WriteAllTextAsync(Path.Combine(outDir, "engine-perf.md"), summary);
        Console.WriteLine(summary);
        var stepSummary = Environment.GetEnvironmentVariable("GITHUB_STEP_SUMMARY");
        if (!string.IsNullOrEmpty(stepSummary))
        {
            await File.AppendAllTextAsync(stepSummary, summary);
        }

        // Only a broken run fails. Measured values are never compared with a threshold.
        return results.Any(r => r.Error is not null) ? 1 : 0;
    }

    private static async Task<ScenarioResult> RunAsync(
        string name, bool useCamera, bool useReplay, byte[][] screen, byte[][] camera,
        TimeSpan warmup, TimeSpan measure, CancellationToken token)
    {
        await using var engine = new EngineAdapter(screen, camera, useCamera, useReplay);
        await engine.StartAsync(token);
        if (useCamera && !engine.OverlayVisible())
        {
            throw new InvalidOperationException("The camera overlay is missing from the output.");
        }

        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < warmup)
        {
            await engine.NextFrameAsync(token);
        }

        var samples = new List<double>(8192);
        var allocatedBefore = GC.GetTotalAllocatedBytes(precise: true);
        var start = Stopwatch.GetTimestamp();
        var previous = start;
        do
        {
            await engine.NextFrameAsync(token);
            var now = Stopwatch.GetTimestamp();
            samples.Add(Stopwatch.GetElapsedTime(previous, now).TotalMilliseconds);
            previous = now;
        }
        while (Stopwatch.GetElapsedTime(start, previous) < measure);

        var allocated = GC.GetTotalAllocatedBytes(precise: true) - allocatedBefore;
        int? replayFrames = useReplay ? engine.ReplayFrames : null;
        if (replayFrames == 0)
        {
            throw new InvalidOperationException("The replay buffer stored no frames.");
        }

        samples.Sort();
        return new ScenarioResult(
            name,
            samples.Count,
            Math.Round(FrameStats.Percentile(samples, 0.50), 2),
            Math.Round(FrameStats.Percentile(samples, 0.95), 2),
            allocated / samples.Count,
            replayFrames,
            null);
    }

    private static string Summarize(List<ScenarioResult> results)
    {
        var sb = new StringBuilder();
        sb.AppendLine("## Engine performance (report only)");
        sb.AppendLine();
        sb.AppendLine($"> {Disclaimer}");
        sb.AppendLine();
        sb.AppendLine("| Scenario | Frames | Median ms/frame | p95 ms/frame | Allocated MiB/frame |");
        sb.AppendLine("| --- | ---: | ---: | ---: | ---: |");
        foreach (var r in results)
        {
            sb.AppendLine(r.Error is null
                ? $"| {r.Name} | {r.Frames} | {r.MedianMs:F2} | {r.P95Ms:F2} | {r.AllocatedBytesPerFrame / 1048576.0:F2} |"
                : $"| {r.Name} | error | - | - | - |");
        }

        sb.AppendLine();
        foreach (var r in results.Where(r => r.Error is not null))
        {
            sb.AppendLine($"- {r.Name}: {r.Error}");
        }

        sb.AppendLine();
        sb.AppendLine(Method);
        return sb.ToString();
    }

    private sealed record ScenarioResult(
        string Name, int Frames, double MedianMs, double P95Ms, long AllocatedBytesPerFrame, int? ReplayFramesBuffered, string? Error);
}

internal static class Frames
{
    public const int Width = 1920;
    public const int Height = 1080;
    public const int CameraWidth = 1280;
    public const int CameraHeight = 720;
    public const byte CameraGreen = 77;
    public const byte CameraRed = 201;
    private const int Count = 4;

    /// <summary>Deterministic desktop-like blocks and fine detail, with a per-frame marker in pixel 0.</summary>
    public static byte[][] Screen() => Build(Width, Height, (f, x, y) =>
    {
        if (x == 0 && y == 0)
        {
            return ((byte)(10 + f), 0, 0);
        }

        var block = ((x + f * 16) / 120 + y / 90) % 6;
        var detail = (x / 3 + y / 5) % 7 == 0 ? 60 : 0;
        return ((byte)(30 + block * 25 + detail), (byte)(120 + block * 10 + detail), (byte)(40 + y / 12 + detail));
    });

    public static byte[][] Camera() => Build(CameraWidth, CameraHeight, (f, x, y) =>
    {
        var centre = Math.Abs(x - CameraWidth / 2) < 200 && Math.Abs(y - CameraHeight / 2) < 150;
        return centre
            ? ((byte)(20 + f), CameraGreen, CameraRed)
            : ((byte)(x / 6 + f * 8), (byte)(y / 4), (byte)((x + y) / 10));
    });

    private static byte[][] Build(int width, int height, Func<int, int, int, (byte B, byte G, byte R)> pixel)
    {
        var frames = new byte[Count][];
        for (var f = 0; f < Count; f++)
        {
            var buffer = new byte[width * height * 4];
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    var o = (y * width + x) * 4;
                    (buffer[o], buffer[o + 1], buffer[o + 2]) = pixel(f, x, y);
                    buffer[o + 3] = 255;
                }
            }

            frames[f] = buffer;
        }

        return frames;
    }
}
