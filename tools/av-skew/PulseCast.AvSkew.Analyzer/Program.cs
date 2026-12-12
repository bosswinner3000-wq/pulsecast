using System.Text.Json;
using PulseCast.AvSkew;

static string? FindFfmpeg()
{
    var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
    foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
    {
        var candidate = Path.Combine(dir.Trim('"'), OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg");
        if (File.Exists(candidate))
        {
            return candidate;
        }
    }

    return null;
}

if (args.Length == 0 || args is ["--help"] or ["-h"])
{
    Console.WriteLine(
        """
        PulseCast.AvSkew.Analyzer — measure flash/beep A/V skew on a receiver recording.

          analyze --input RECORDING [--ffmpeg PATH] [--out REPORT.json] [--mode NAME]

        Targets (issue #5): |skew| ≤ 50 ms after ≤ 5 s settling; |Δskew| ≤ 33 ms (initial→final; one frame @ 30 fps).
        """);
    return args.Length == 0 ? 2 : 0;
}

if (!string.Equals(args[0], "analyze", StringComparison.OrdinalIgnoreCase))
{
    Console.Error.WriteLine("First argument must be 'analyze'.");
    return 2;
}

string? input = null;
string? ffmpeg = null;
string? outPath = null;
var mode = "av-sync-60min";

for (var i = 1; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--input" when i + 1 < args.Length:
            input = args[++i];
            break;
        case "--ffmpeg" when i + 1 < args.Length:
            ffmpeg = args[++i];
            break;
        case "--out" when i + 1 < args.Length:
            outPath = args[++i];
            break;
        case "--mode" when i + 1 < args.Length:
            mode = args[++i];
            break;
        default:
            Console.Error.WriteLine($"Unknown arg: {args[i]}");
            return 2;
    }
}

if (string.IsNullOrWhiteSpace(input))
{
    Console.Error.WriteLine("--input is required.");
    return 2;
}

ffmpeg ??= FindFfmpeg();
if (string.IsNullOrWhiteSpace(ffmpeg) || !File.Exists(ffmpeg))
{
    Console.Error.WriteLine("ffmpeg not found; pass --ffmpeg PATH.");
    return 2;
}

outPath ??= Path.Combine(Path.GetDirectoryName(Path.GetFullPath(input)) ?? ".", "av-sync-skew-report.json");

try
{
    var report = await FfmpegMediaExtract.AnalyzeRecordingAsync(ffmpeg, input, mode: mode).ConfigureAwait(false);
    var json = JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true });
    await File.WriteAllTextAsync(outPath, json).ConfigureAwait(false);
    Console.WriteLine($"RESULT={report.Result}");
    Console.WriteLine($"skewAtSettlingMs={report.SkewAtSettlingMs}");
    Console.WriteLine($"initialSkewMs={report.InitialSkewMs}");
    Console.WriteLine($"finalSkewMs={report.FinalSkewMs}");
    Console.WriteLine($"skewChangeMs={report.SkewChangeMs}");
    Console.WriteLine($"pairs={report.PairCount}");
    Console.WriteLine($"wrote {outPath}");
    if (!string.IsNullOrEmpty(report.Reason))
    {
        Console.WriteLine($"reason={report.Reason}");
    }

    return report.Result switch
    {
        "PASS" => 0,
        "FAIL" => 1,
        _ => 3
    };
}
catch (Exception ex)
{
    Console.Error.WriteLine(ex.Message);
    return 2;
}
