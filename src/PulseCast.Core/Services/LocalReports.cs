using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PulseCast.App.Services;

internal enum CrashSource { Unhandled, UiThread, UnobservedTask }

/// <summary>The only fields a performance report can hold.</summary>
internal sealed record PerformanceSummary(
    string? Encoder,
    bool Failed,
    double DurationSeconds,
    double? AverageFps,
    long? EncoderDroppedFrames,
    long? CaptureDroppedFrames,
    double? P95LatencyMs,
    int Reconnects,
    bool DestinationFailed = false,
    Capture.VerticalEncoderStats? Vertical = null);

/// <summary>
/// Writes small crash and performance reports on this PC only. Every field is allowlisted:
/// exception messages, stack text, and file paths are never read. Strings that remain also
/// pass through <see cref="DiagnosticRedactor"/>. Writing never throws.
/// </summary>
internal sealed class LocalReports
{
    internal const int MaxReportsPerKind = 20;
    internal const int MaxUnobservedReportsPerRun = 3;
    private const int MaxExceptions = 5;
    private const int MaxFrames = 40;

    private static readonly HashSet<string> KnownEncoders = new(StringComparer.Ordinal)
    {
        "h264_nvenc", "h264_qsv", "h264_amf", "h264_mf", "libx264"
    };

    private static readonly Regex CodeName = new(@"^[A-Za-z0-9_.+<>|`]{1,300}\z", RegexOptions.Compiled);
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private readonly object _gate = new();
    private readonly string _version;
    private volatile string[] _secrets = [];
    private int _unobserved;

    public LocalReports(string directory, string? version = null)
    {
        Folder = directory;
        _version = Version.TryParse(version, out var parsed)
            ? parsed.ToString()
            : typeof(LocalReports).Assembly.GetName().Version?.ToString(3) ?? "unknown";
    }

    public static string DefaultFolder =>
        Path.Combine(Path.GetDirectoryName(Capture.PipelineTelemetry.DefaultReportPath)!, "reports");

    public string Folder { get; }

    /// <summary>Remembers the current session's keys and destinations for the second redaction layer.</summary>
    public void RememberSecrets(params string?[] values)
    {
        var secrets = new HashSet<string>(StringComparer.Ordinal);
        foreach (var value in values)
        {
            if (string.IsNullOrWhiteSpace(value)) continue;
            secrets.Add(value);
            if (Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Host.Length > 0) secrets.Add(uri.Host);
        }

        // Very short values would only shred unrelated method names.
        _secrets = secrets.Where(s => s.Length >= 4).OrderByDescending(s => s.Length).ToArray();
    }

    /// <summary>Catches crashes on background threads. The host adds its own UI-thread hook.</summary>
    public void InstallProcessHandlers()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => WriteCrash(e.ExceptionObject as Exception, CrashSource.Unhandled);
        TaskScheduler.UnobservedTaskException += (_, e) => WriteCrash(e.Exception, CrashSource.UnobservedTask);
    }

    public string? WriteCrash(Exception? exception, CrashSource source)
    {
        try
        {
            // Forgotten background tasks must not push real crashes out.
            if (source == CrashSource.UnobservedTask && Interlocked.Increment(ref _unobserved) > MaxUnobservedReportsPerRun)
            {
                return null;
            }

            var exceptions = new List<object>();
            var queue = new Queue<Exception>();
            if (exception is not null) queue.Enqueue(exception);
            while (queue.Count > 0 && exceptions.Count < MaxExceptions)
            {
                var current = queue.Dequeue();
                exceptions.Add(new
                {
                    type = SafeName(current.GetType().FullName),
                    hresult = $"0x{current.HResult:X8}",
                    methods = new StackTrace(current, fNeedFileInfo: false).GetFrames().Take(MaxFrames)
                        .Select(f => f.GetMethod())
                        .Where(m => m is not null)
                        .Select(m => SafeName($"{m!.DeclaringType?.FullName}.{m.Name}"))
                        .ToArray()
                });

                if (current is AggregateException aggregate)
                {
                    foreach (var inner in aggregate.InnerExceptions.Take(MaxExceptions)) queue.Enqueue(inner);
                }
                else if (current.InnerException is { } inner)
                {
                    queue.Enqueue(inner);
                }
            }

            var report = new
            {
                schema = "pulsecast.crash.v1",
                writtenUtc = Now(),
                version = _version,
                os = Environment.OSVersion.Version.ToString(),
                source = source.ToString(),
                exceptions
            };
            // A dedicated thread avoids a starved pool; a stalled disk delays the handler 2 s at most.
            var write = Task.Factory.StartNew(() =>
            {
                try { return Write("crash", report); }
                catch { return null; }
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            return write.Wait(TimeSpan.FromSeconds(2)) ? write.Result : null;
        }
        catch
        {
            return null;
        }
    }

    public string? WritePerformance(PerformanceSummary summary)
    {
        try
        {
            return Write("session", new
            {
                schema = "pulsecast.session.v1",
                writtenUtc = Now(),
                version = _version,
                encoder = summary.Encoder is { } id && KnownEncoders.Contains(id) ? Clean(id) : "unknown",
                outcome = summary.Failed ? "failed" : summary.DestinationFailed ? "partial" : "stopped",
                durationSeconds = Round(summary.DurationSeconds),
                averageFps = Round(summary.AverageFps),
                encoderDroppedFrames = summary.EncoderDroppedFrames,
                captureDroppedFrames = summary.CaptureDroppedFrames,
                p95LatencyMs = Round(summary.P95LatencyMs),
                reconnects = summary.Reconnects,
                verticalEncoder = summary.Vertical is { } v
                    ? new
                    {
                        frames = v.Frames,
                        averageFps = Round(v.AverageFps),
                        speed = Round(v.Speed),
                        minSpeed = Round(v.MinSpeed),
                        droppedFrames = v.DroppedFrames,
                        bitrateKbps = Round(v.BitrateKbps)
                    }
                    : null
            });
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Opens the folder in File Explorer. Returns false if that fails.</summary>
    public bool TryOpenFolder()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            using var _ = Process.Start(new ProcessStartInfo(Folder) { UseShellExecute = true });
            return true;
        }
        catch
        {
            return false;
        }
    }

    private string? Write(string kind, object report)
    {
        var json = JsonSerializer.Serialize(report, Json);
        // A stuck disk on another thread must not hang a crashing app.
        if (!Monitor.TryEnter(_gate, TimeSpan.FromSeconds(2))) return null;
        try
        {
            Directory.CreateDirectory(Folder);
            var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fffffff", CultureInfo.InvariantCulture);
            var path = Path.Combine(Folder, $"{kind}-{stamp}-{Guid.NewGuid().ToString("N")[..6]}.json");
            File.WriteAllText(path, json);
            foreach (var old in Directory.GetFiles(Folder, $"{kind}-*.json")
                         .OrderByDescending(Path.GetFileName, StringComparer.Ordinal).Skip(MaxReportsPerKind))
            {
                try { File.Delete(old); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }

            return path;
        }
        finally
        {
            Monitor.Exit(_gate);
        }
    }

    private string SafeName(string? name) => name is not null && CodeName.IsMatch(name) ? Clean(name) : "unknown";

    private string Clean(string value) => DiagnosticRedactor.Redact(value, _secrets);

    private static string Now() => DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);

    private static double? Round(double? value) =>
        value is { } v && double.IsFinite(v) ? Math.Round(Math.Max(0, v), 2) : null;
}
