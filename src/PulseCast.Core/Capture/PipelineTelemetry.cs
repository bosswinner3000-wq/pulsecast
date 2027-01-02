using System.Globalization;
using System.Text.Json;

namespace PulseCast.App.Capture;

/// <summary>
/// Per-stage compose/publish timing and FPS estimates for the CPU encoder bridge.
/// Complements <see cref="CopyAccounting"/>; does not claim GPU residency.
/// On stop, <see cref="WriteSessionReport"/> writes a JSON snapshot for Dev P95/drop checks.
/// </summary>
public sealed class PipelineTelemetry
{
    public const int MaxStoredSamples = 36_000; // ~20 min @ 30 fps

    /// <summary>
    /// Default findable path for the last session report:
    /// <c>%LOCALAPPDATA%\PulseCast\telemetry\pipeline-last.json</c>
    /// </summary>
    public static string DefaultReportPath =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "PulseCast",
            "telemetry",
            "pipeline-last.json");

    private readonly object _sampleGate = new();
    private readonly List<double> _composeLatencyMs = new();
    private readonly List<double> _pipelineLatencyMs = new();

    private long _composeNanosTotal;
    private long _composeSamples;
    private long _lastComposeTimestamp100Ns;
    private long _composeGeneration;
    private long _lastPipelinedComposeGeneration;
    private long _publishedVideoInWindow;
    private long _windowStartTimestamp100Ns;
    private int _fpsWindowStarted; // 0 = not started (allows publish ts == 0)
    private long _estimatedFpsX100;
    private long _verticalCanvasFrames;
    private long _verticalComposeNanosTotal;
    private string? _lastReportPath;
    private long _freshFrames;
    private long _repeatedFrames;
    private long _skippedFrames;
    private readonly List<string> _healthEvents = new();
    private long _stageFrames;
    private long _readTicks;
    private long _prepareTicks;
    private long _writeTicks;
    private long _lateTicks;
    private long _startupRealignments;

    /// <summary>Splits the time of one new frame so a low fresh rate can be traced to a stage.</summary>
    internal void RecordStages(TimeSpan late, TimeSpan read, TimeSpan prepare, TimeSpan write)
    {
        Interlocked.Add(ref _lateTicks, late.Ticks);
        Interlocked.Add(ref _readTicks, read.Ticks);
        Interlocked.Add(ref _prepareTicks, prepare.Ticks);
        Interlocked.Add(ref _writeTicks, write.Ticks);
        Interlocked.Increment(ref _stageFrames);
    }

    internal void RecordStartupRealignment() => Interlocked.Increment(ref _startupRealignments);

    internal long StartupRealignments => Interlocked.Read(ref _startupRealignments);

    private double StageMeanMs(ref long ticks)
    {
        var frames = Interlocked.Read(ref _stageFrames);
        return frames == 0 ? 0 : TimeSpan.FromTicks(Interlocked.Read(ref ticks)).TotalMilliseconds / frames;
    }

    /// <summary>Output slots filled with a frame produced for that slot.</summary>
    public long FreshFrames => Interlocked.Read(ref _freshFrames);

    /// <summary>Missed slots filled by repeating the latest frame.</summary>
    public long RepeatedFrames => Interlocked.Read(ref _repeatedFrames);

    /// <summary>Missed slots given up beyond the catch-up cap.</summary>
    public long SkippedFrames => Interlocked.Read(ref _skippedFrames);

    public void RecordFreshFrame() => Interlocked.Increment(ref _freshFrames);

    public void RecordRepeatedFrame() => Interlocked.Increment(ref _repeatedFrames);

    public void RecordSkippedFrames(long count)
    {
        if (count > 0)
        {
            Interlocked.Add(ref _skippedFrames, count);
        }
    }

    /// <summary>Keeps the trigger details of a health warning for the session report.</summary>
    public void RecordHealthEvent(string detail)
    {
        var redacted = Services.DiagnosticRedactor.Redact(detail);
        lock (_sampleGate)
        {
            if (_healthEvents.Count < 100)
            {
                _healthEvents.Add(redacted);
            }
        }
    }

    public long ComposeSamples => Interlocked.Read(ref _composeSamples);

    /// <summary>Portrait (second) canvas frames composed — Milestone 2.3 load counter.</summary>
    public long VerticalCanvasFrames => Interlocked.Read(ref _verticalCanvasFrames);

    /// <summary>Mean vertical-canvas compose time in milliseconds, or 0 when unused.</summary>
    public double MeanVerticalComposeLatencyMs
    {
        get
        {
            var frames = Interlocked.Read(ref _verticalCanvasFrames);
            if (frames <= 0)
            {
                return 0;
            }

            var nanos = Interlocked.Read(ref _verticalComposeNanosTotal);
            return nanos / (double)frames / 1_000_000.0;
        }
    }

    internal VerticalEncoderLoad? VerticalEncoder { get; set; }

    /// <summary>Vertical encoder load, or null when no vertical encoder reported progress.</summary>
    public VerticalEncoderStats? VerticalEncoderStats => VerticalEncoder?.Snapshot();

    public string? LastReportPath => _lastReportPath;

    /// <summary>Mean compose time in milliseconds, or 0 when no samples.</summary>
    public double MeanComposeLatencyMs
    {
        get
        {
            var samples = Interlocked.Read(ref _composeSamples);
            if (samples <= 0)
            {
                return 0;
            }

            var nanos = Interlocked.Read(ref _composeNanosTotal);
            return nanos / (double)samples / 1_000_000.0;
        }
    }

    /// <summary>Recent publish FPS × 100 (e.g. 2997 ≈ 29.97).</summary>
    public long EstimatedFpsX100 => Interlocked.Read(ref _estimatedFpsX100);

    public void RecordCompose(TimeSpan elapsed, long timestamp100Ns)
    {
        if (elapsed < TimeSpan.Zero)
        {
            return;
        }

        Interlocked.Add(ref _composeNanosTotal, elapsed.Ticks * 100);
        Interlocked.Increment(ref _composeSamples);
        var ms = elapsed.TotalMilliseconds;
        lock (_sampleGate)
        {
            AppendCapped(_composeLatencyMs, ms);
        }

        // Stamp first, then generation, so a publish observes the new stamp with the new id.
        Interlocked.Exchange(ref _lastComposeTimestamp100Ns, timestamp100Ns);
        Interlocked.Increment(ref _composeGeneration);
    }

    /// <summary>
    /// Records a published video frame using a monotonic publish clock (100 ns ticks).
    /// Pipeline latency is the delay from a compose to the first publish of that compose.
    /// Paced repeats of a static frame keep the same compose and must not accumulate hold time.
    /// </summary>
    /// <summary>
    /// Counts one portrait-canvas compose so the second-canvas encoder/CPU load
    /// stays visible in session telemetry (Milestone 2.3).
    /// </summary>
    public void RecordVerticalCanvas(TimeSpan elapsed)
    {
        if (elapsed < TimeSpan.Zero)
        {
            return;
        }

        Interlocked.Add(ref _verticalComposeNanosTotal, elapsed.Ticks * 100);
        Interlocked.Increment(ref _verticalCanvasFrames);
    }

    public void RecordPublishedVideo(long publishTimestamp100Ns)
    {
        var composeStamp = Interlocked.Read(ref _lastComposeTimestamp100Ns);
        var composeGeneration = Interlocked.Read(ref _composeGeneration);
        if (composeGeneration > 0 && composeStamp > 0 && publishTimestamp100Ns >= composeStamp)
        {
            var seen = Interlocked.Exchange(ref _lastPipelinedComposeGeneration, composeGeneration);
            if (seen != composeGeneration)
            {
                var pipelineMs = (publishTimestamp100Ns - composeStamp) / 10_000.0;
                lock (_sampleGate)
                {
                    AppendCapped(_pipelineLatencyMs, pipelineMs);
                }
            }
        }

        if (Interlocked.CompareExchange(ref _fpsWindowStarted, 1, 0) == 0)
        {
            Interlocked.Exchange(ref _windowStartTimestamp100Ns, publishTimestamp100Ns);
            Interlocked.Exchange(ref _publishedVideoInWindow, 1);
            return;
        }

        var windowStart = Interlocked.Read(ref _windowStartTimestamp100Ns);
        var count = Interlocked.Increment(ref _publishedVideoInWindow);
        var elapsed100Ns = publishTimestamp100Ns - windowStart;
        if (elapsed100Ns >= 10_000_000) // ≥1 s
        {
            var fpsX100 = (long)Math.Round(count * 100.0 * 10_000_000.0 / elapsed100Ns);
            Interlocked.Exchange(ref _estimatedFpsX100, fpsX100);
            Interlocked.Exchange(ref _windowStartTimestamp100Ns, publishTimestamp100Ns);
            Interlocked.Exchange(ref _publishedVideoInWindow, 0);
        }
    }

    public double PercentileComposeLatencyMs(double percentile)
    {
        lock (_sampleGate)
        {
            return Percentile(_composeLatencyMs, percentile);
        }
    }

    internal void CopyPipelineSamplesTo(List<double> target)
    {
        lock (_sampleGate)
        {
            target.AddRange(_pipelineLatencyMs);
        }

        if (target.Count > MaxStoredSamples) target.RemoveRange(0, target.Count - MaxStoredSamples);
    }

    internal static double P95(IReadOnlyList<double> samples) => Percentile(samples, 0.95);

    public double PercentilePipelineLatencyMs(double percentile)
    {
        lock (_sampleGate)
        {
            return Percentile(_pipelineLatencyMs, percentile);
        }
    }

    /// <summary>
    /// Writes session JSON for Dev gates (P95 ≤ 150 ms, drops ≤ 1%).
    /// Returns the path written. Returns null and leaves any previous file in place
    /// when this session has no compose or pipeline samples (empty or failed start).
    /// </summary>
    public string? WriteSessionReport(CopyAccounting? copies, string? path = null)
    {
        path ??= DefaultReportPath;
        double[] compose;
        double[] pipeline;
        lock (_sampleGate)
        {
            compose = _composeLatencyMs.ToArray();
            pipeline = _pipelineLatencyMs.ToArray();
        }

        if (compose.Length == 0 && pipeline.Length == 0)
        {
            return null;
        }

        var vPub = copies?.VideoFramesPublished ?? 0;
        var vDrop = copies?.DroppedVideoFrames ?? 0;
        var aPub = copies?.AudioChunksPublished ?? 0;
        var aDrop = copies?.DroppedAudioChunks ?? 0;
        var vTotal = vPub + vDrop;
        var aTotal = aPub + aDrop;

        var payload = new Dictionary<string, object?>
        {
            ["schema"] = "pulsecast.pipeline-telemetry.v1",
            ["writtenUtc"] = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
            ["compose_ms_mean"] = MeanComposeLatencyMs,
            ["compose_ms_p50"] = Percentile(compose, 0.50),
            ["compose_ms_p95"] = Percentile(compose, 0.95),
            ["compose_n"] = compose.Length,
            ["pipeline_ms_mean"] = pipeline.Length == 0 ? 0.0 : pipeline.Average(),
            ["pipeline_ms_p50"] = Percentile(pipeline, 0.50),
            ["pipeline_ms_p95"] = Percentile(pipeline, 0.95),
            ["pipeline_n"] = pipeline.Length,
            ["fps_est"] = EstimatedFpsX100 / 100.0,
            ["v_pub"] = vPub,
            ["v_drop"] = vDrop,
            ["a_pub"] = aPub,
            ["a_drop"] = aDrop,
            ["v_drop_rate"] = vTotal <= 0 ? 0.0 : vDrop / (double)vTotal,
            ["a_drop_rate"] = aTotal <= 0 ? 0.0 : aDrop / (double)aTotal,
            ["v_fresh"] = FreshFrames,
            ["v_repeat"] = RepeatedFrames,
            ["v_skip"] = SkippedFrames,
            ["health_events"] = HealthEventsSnapshot(),
            ["stage_ms_mean"] = new Dictionary<string, double>
            {
                ["late_start"] = StageMeanMs(ref _lateTicks),
                ["read_compose"] = StageMeanMs(ref _readTicks),
                ["layers_preview"] = StageMeanMs(ref _prepareTicks),
                ["pipe_write"] = StageMeanMs(ref _writeTicks)
            },
            ["startup_realignments"] = StartupRealignments,
            ["vertical_canvas_frames"] = VerticalCanvasFrames,
            ["vertical_canvas_compose_ms_mean"] = MeanVerticalComposeLatencyMs,
            ["targets"] = new Dictionary<string, object>
            {
                ["p95_pipeline_ms_max"] = 150,
                ["drop_rate_max"] = 0.01
            }
        };

        if (VerticalEncoderStats is { } encoder)
        {
            payload["vertical_encoder"] = new Dictionary<string, object?>
            {
                ["samples"] = encoder.Samples,
                ["frames"] = encoder.Frames,
                ["fps_avg"] = encoder.AverageFps,
                ["speed"] = encoder.Speed,
                ["speed_min"] = encoder.MinSpeed,
                ["dropped_frames"] = encoder.DroppedFrames,
                ["bitrate_kbps"] = encoder.BitrateKbps
            };
        }

        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var json = JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(path, json);
        _lastReportPath = path;
        return path;
    }

    public void Reset()
    {
        Interlocked.Exchange(ref _freshFrames, 0);
        Interlocked.Exchange(ref _repeatedFrames, 0);
        Interlocked.Exchange(ref _skippedFrames, 0);
        Interlocked.Exchange(ref _stageFrames, 0);
        Interlocked.Exchange(ref _readTicks, 0);
        Interlocked.Exchange(ref _prepareTicks, 0);
        Interlocked.Exchange(ref _writeTicks, 0);
        Interlocked.Exchange(ref _lateTicks, 0);
        Interlocked.Exchange(ref _startupRealignments, 0);
        Interlocked.Exchange(ref _composeNanosTotal, 0);
        Interlocked.Exchange(ref _composeSamples, 0);
        Interlocked.Exchange(ref _lastComposeTimestamp100Ns, 0);
        Interlocked.Exchange(ref _composeGeneration, 0);
        Interlocked.Exchange(ref _lastPipelinedComposeGeneration, 0);
        Interlocked.Exchange(ref _publishedVideoInWindow, 0);
        Interlocked.Exchange(ref _windowStartTimestamp100Ns, 0);
        Interlocked.Exchange(ref _fpsWindowStarted, 0);
        Interlocked.Exchange(ref _estimatedFpsX100, 0);
        Interlocked.Exchange(ref _verticalCanvasFrames, 0);
        Interlocked.Exchange(ref _verticalComposeNanosTotal, 0);
        VerticalEncoder = null;
        lock (_sampleGate)
        {
            _composeLatencyMs.Clear();
            _pipelineLatencyMs.Clear();
            _healthEvents.Clear();
        }
    }

    public string Summarize()
    {
        var summary =
            $"compose_ms_mean={MeanComposeLatencyMs:0.###} compose_n={ComposeSamples} " +
            $"compose_p95={PercentileComposeLatencyMs(0.95):0.###} " +
            $"pipeline_p95={PercentilePipelineLatencyMs(0.95):0.###} " +
            $"fps_est={(EstimatedFpsX100 / 100.0):0.##}";
        var vertical = VerticalCanvasFrames;
        if (vertical > 0)
        {
            summary +=
                $" vertical_n={vertical} vertical_ms_mean={MeanVerticalComposeLatencyMs:0.###}";
        }

        if (VerticalEncoderStats is { } encoder)
        {
            summary += $" vertical_enc_frames={encoder.Frames} vertical_enc_fps={encoder.AverageFps ?? 0:0.##}" +
                $" vertical_enc_speed={encoder.Speed ?? 0:0.##}x vertical_enc_drop={encoder.DroppedFrames ?? 0}";
        }

        var repeated = RepeatedFrames;
        var skipped = SkippedFrames;
        if (repeated > 0 || skipped > 0)
        {
            summary += $" v_fresh={FreshFrames} v_repeat={repeated} v_skip={skipped}";
        }

        return summary;
    }

    private string[] HealthEventsSnapshot()
    {
        lock (_sampleGate)
        {
            return _healthEvents.ToArray();
        }
    }

    private static void AppendCapped(List<double> samples, double value)
    {
        if (samples.Count >= MaxStoredSamples)
        {
            samples.RemoveAt(0);
        }

        samples.Add(value);
    }

    private static double Percentile(IReadOnlyList<double> samples, double percentile)
    {
        if (samples.Count == 0)
        {
            return 0;
        }

        percentile = Math.Clamp(percentile, 0, 1);
        var sorted = samples.OrderBy(static v => v).ToArray();
        if (sorted.Length == 1)
        {
            return sorted[0];
        }

        var rank = percentile * (sorted.Length - 1);
        var lo = (int)Math.Floor(rank);
        var hi = (int)Math.Ceiling(rank);
        if (lo == hi)
        {
            return sorted[lo];
        }

        var t = rank - lo;
        return sorted[lo] + (sorted[hi] - sorted[lo]) * t;
    }
}
