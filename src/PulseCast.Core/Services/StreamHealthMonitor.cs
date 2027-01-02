namespace PulseCast.App.Services;

public enum StreamHealthKind
{
    EncoderOverload,
    DroppedFrames,
    StepDownApplied
}

public sealed record StreamHealthEvent(
    StreamHealthKind Kind,
    DateTimeOffset AtUtc,
    string PlainStatus,
    string SuggestedAction,
    string Detail);

public sealed record StreamHealthWarning(
    StreamHealthKind Kind,
    string PlainStatus,
    string SuggestedAction);

public sealed record StepDownResult(
    int PreviousBitrateKbps,
    int NewBitrateKbps,
    string Explanation)
{
    public const string AppliedFooter =
        "Video quality stepped down for the next reconnect or Go live. Live bitrate is not rewritten mid-encode.";

    public bool Decreased => NewBitrateKbps < PreviousBitrateKbps;

    /// <summary>
    /// Footer after the click. A no-op at the bitrate floor keeps <see cref="Explanation"/>
    /// ("already at the minimum") instead of claiming a step-down.
    /// </summary>
    public string FooterText => Decreased ? AppliedFooter : Explanation;
}

/// <summary>
/// Result of one progress sample. <see cref="Changed"/> is true only when the active
/// warning is raised, replaced, or cleared. Repeating the same warning is not a change.
/// </summary>
public readonly record struct StreamHealthObservation(StreamHealthWarning? Warning, bool Changed);

/// <summary>Cumulative output-slot counts from the capture bridge.</summary>
public readonly record struct PacedFrameCounts(long Fresh, long Repeated, long Skipped);

/// <summary>
/// Detects encoder overload / dropped frames from FFmpeg <c>-progress</c> snapshots
/// while live. Thresholds are predeclared:
/// <list type="bullet">
/// <item>FPS and speed are measured over the last <see cref="WindowLength"/> from <c>frame</c> and <c>out_time</c> deltas. FFmpeg's cumulative values are used until the window spans one second or when those counters are absent.</item>
/// <item>Slots the bridge filled by repeating a frame, or skipped, do not count toward FPS.</item>
/// <item>FPS below 85% of target for <see cref="ConsecutiveNeeded"/> samples → overload</item>
/// <item>Parsed speed below 0.90 for the same streak → overload</item>
/// <item>Rising <c>drop_frames</c> by ≥30 between samples → dropped frames</item>
/// <item><c>drop_frames</c> staying at 0 (or any delta below the threshold) does not skip fps/speed</item>
/// <item>The first <see cref="WarmupSamples"/> progress samples are ignored for fps/speed and drop deltas. FFmpeg's cumulative fps/speed ramp at a healthy start (and after reconnect) otherwise looks like overload. Those samples still set the <c>drop_frames</c> baseline.</item>
/// <item>With <see cref="TolerateRepeatedFrames"/>, output that keeps real time but repeats frames warns only below <see cref="FreshFpsFloorRatio"/> for <see cref="FreshFpsSamples"/> samples, or after the usual streak below <see cref="SevereFreshFpsFloorRatio"/>.</item>
/// <item>An active warning clears after <see cref="RecoverySamples"/> healthy samples</item>
/// </list>
/// Quality is never changed silently — callers must invoke <see cref="ApplyStepDown"/>.
/// Shared fields are guarded so stdout drain, the UI step-down, and the post-stream summary can overlap.
/// </summary>
public sealed class StreamHealthMonitor
{
    public const double FpsFloorRatio = 0.85;
    public const double SpeedFloor = 0.90;
    /// <summary>
    /// Floor for new frames while output keeps real time. The Jan 2, 2027 Dell soak held
    /// 23-25 new frames/s of 30 at 0.998x with no dropped frames, just under the 85% floor
    /// set for encoder output, and the warning came and went 43 times.
    /// </summary>
    public const double FreshFpsFloorRatio = 0.70;
    /// <summary>Below this share of new frames the ordinary short streak applies.</summary>
    public const double SevereFreshFpsFloorRatio = 0.50;
    /// <summary>New frames must recover to this share before that warning clears.</summary>
    public const double FreshFpsRecoveryRatio = 0.80;
    /// <summary>About 10 s, so a brief dip such as one after Go live does not warn.</summary>
    public const int FreshFpsSamples = 20;
    public const int FreshFpsRecoverySamples = 10;
    public const long DropFramesDeltaThreshold = 30;
    public const double StepDownFactor = 0.75;
    /// <summary>
    /// First progress samples skipped after start and after reconnect.
    /// Ten samples is about 5 seconds at FFmpeg's 0.5 s progress cadence.
    /// Calibrated on a 720p libx264 ramp that stayed under 0.90x for nine samples.
    /// Synthetic 720p and 1080p h264_mf encodes stayed above 1.0x, so the count is unchanged.
    /// </summary>
    public const int DefaultWarmupSamples = 10;

    public static readonly TimeSpan WindowLength = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan MinimumWindow = TimeSpan.FromSeconds(1);

    private readonly object _sync = new();
    private readonly List<WindowSample> _window = new();
    private Func<PacedFrameCounts?>? _pacedFrames;
    private readonly double _targetFps;
    private readonly int _warmupSamples;
    private readonly List<StreamHealthEvent> _events = new();
    private int _lowStreak;
    private bool _tolerateRepeats;
    private int _lowFreshStreak;
    private bool _freshWarning;
    private int _healthyStreak;
    private int _warmupRemaining;
    private long? _lastDropFrames;
    private StreamHealthWarning? _activeWarning;

    public StreamHealthMonitor(
        double targetFps = 30,
        int consecutiveNeeded = 3,
        int warmupSamples = DefaultWarmupSamples,
        int recoverySamples = 0)
    {
        _targetFps = targetFps > 0 ? targetFps : 30;
        ConsecutiveNeeded = consecutiveNeeded < 1 ? 1 : consecutiveNeeded;
        _warmupSamples = warmupSamples < 0 ? 0 : warmupSamples;
        _warmupRemaining = _warmupSamples;
        RecoverySamples = recoverySamples < 1 ? ConsecutiveNeeded : recoverySamples;
    }

    public int ConsecutiveNeeded { get; }

    public int RecoverySamples { get; }

    public int WarmupSamples => _warmupSamples;

    public IReadOnlyList<StreamHealthEvent> Events
    {
        get
        {
            lock (_sync)
            {
                return _events.ToArray();
            }
        }
    }

    public StreamHealthWarning? ActiveWarning
    {
        get
        {
            lock (_sync)
            {
                return _activeWarning;
            }
        }
    }

    /// <summary>Supplies bridge counts so repeated frames are scored separately.</summary>
    internal void UsePacedFrames(Func<PacedFrameCounts?> source)
    {
        lock (_sync)
        {
            _pacedFrames = source;
        }
    }


    /// <summary>
    /// Judges repeated frames on their own, slower rule while the encoder keeps real time.
    /// Slow encoder output is judged as before.
    /// </summary>
    internal void TolerateRepeatedFrames()
    {
        lock (_sync)
        {
            _tolerateRepeats = true;
        }
    }

    public StreamHealthObservation Observe(FfmpegProgressSnapshot snapshot)
        => Observe(snapshot, System.Diagnostics.Stopwatch.GetElapsedTime(0));

    /// <param name="now">Monotonic time at which the snapshot arrived.</param>
    internal StreamHealthObservation Observe(FfmpegProgressSnapshot snapshot, TimeSpan now)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        lock (_sync)
        {
            // Warm-up samples fill the window so the first scored sample has history.
            RecordWindowSample(snapshot, now);

            // Healthy encodes report a low cumulative fps and a low speed for the
            // first few progress blocks. Ignore that window entirely. Still record
            // drop_frames so the first scored sample deltas against the latest count.
            if (_warmupRemaining > 0)
            {
                _warmupRemaining--;
                if (TryReadDropFrames(snapshot, out var warmupDrops))
                {
                    _lastDropFrames = warmupDrops;
                }

                return new StreamHealthObservation(_activeWarning, false);
            }

            var changed = false;
            StreamHealthWarning? announced = null;

            // A stable drop counter, including drop_frames=0 on every sample, must not
            // return before fps/speed are evaluated. Only a real rise raises a drop warning.
            if (TryReadDropFrames(snapshot, out var drops))
            {
                if (_lastDropFrames is long prior)
                {
                    var delta = drops - prior;
                    _lastDropFrames = drops;
                    if (delta >= DropFramesDeltaThreshold &&
                        TryRaise(
                            StreamHealthKind.DroppedFrames,
                            "Frames are being dropped under load.",
                            "Lower video quality",
                            $"drop_frames={drops} delta={delta}",
                            out var dropWarning))
                    {
                        changed = true;
                        announced = dropWarning;
                    }
                }
                else
                {
                    _lastDropFrames = drops;
                }
            }

            var kind = Classify(snapshot, out var detail, out var severeRepeats);
            if (kind == SampleKind.Startup)
            {
                kind = SampleKind.Overload;
            }

            if (kind == SampleKind.LowFresh)
            {
                _healthyStreak = 0;
                _lowStreak = 0;
                _lowFreshStreak++;
                if (_lowFreshStreak >= FreshFpsSamples &&
                    TryRaise(
                        StreamHealthKind.EncoderOverload,
                        "Encoder looks overloaded — output is falling behind.",
                        "Lower video quality",
                        $"{detail} streak={_lowFreshStreak}",
                        out var freshWarning))
                {
                    changed = true;
                    announced = freshWarning;
                    _freshWarning = true;
                }

                return Snapshot(changed, announced);
            }

            _lowFreshStreak = kind == SampleKind.Overload ? _lowFreshStreak + 1 : 0;
            if (kind == SampleKind.Overload)
            {
                _healthyStreak = 0;
                _lowStreak++;
                if (_lowStreak >= ConsecutiveNeeded &&
                    TryRaise(
                        StreamHealthKind.EncoderOverload,
                        "Encoder looks overloaded — output is falling behind.",
                        "Lower video quality",
                        $"{detail} streak={_lowStreak}",
                        out var overloadWarning))
                {
                    _freshWarning = severeRepeats;
                    changed = true;
                    announced = overloadWarning;
                }

                return Snapshot(changed, announced);
            }

            _lowStreak = 0;
            if (changed)
            {
                // This sample just raised a drop warning. Do not clear it as "healthy".
                _healthyStreak = 0;
                return Snapshot(true, announced);
            }

            _healthyStreak++;
            if (_activeWarning is not null &&
                _healthyStreak >= (_freshWarning ? Math.Max(RecoverySamples, FreshFpsRecoverySamples) : RecoverySamples))
            {
                _activeWarning = null;
                _freshWarning = false;
                _healthyStreak = 0;
                return new StreamHealthObservation(null, true);
            }

            return Snapshot(false, null);
        }
    }

    public StepDownResult ApplyStepDown(int currentBitrateKbps, int minBitrateKbps)
    {
        lock (_sync)
        {
            var previous = currentBitrateKbps;
            var next = (int)Math.Round(currentBitrateKbps * StepDownFactor);
            if (next < minBitrateKbps)
            {
                next = minBitrateKbps;
            }

            if (next >= previous && previous > minBitrateKbps)
            {
                next = Math.Max(minBitrateKbps, previous - 500);
            }

            if (next == previous)
            {
                _activeWarning = null;
                _lowStreak = 0;
                _lowFreshStreak = 0;
                _freshWarning = false;
                _healthyStreak = 0;
                return new StepDownResult(
                    previous,
                    previous,
                    $"Video quality is already at the minimum of {previous} kbps.");
            }

            var explanation =
                $"Stepped down Video quality from {previous} kbps to {next} kbps (one click; not automatic).";
            _events.Add(new StreamHealthEvent(
                StreamHealthKind.StepDownApplied,
                DateTimeOffset.UtcNow,
                explanation,
                SuggestedAction: string.Empty,
                Detail: explanation));
            _activeWarning = null;
            _lowStreak = 0;
            _lowFreshStreak = 0;
            _freshWarning = false;
            _healthyStreak = 0;
            return new StepDownResult(previous, next, explanation);
        }
    }

    public string BuildPostStreamSummary()
    {
        lock (_sync)
        {
            if (_events.Count == 0)
            {
                return "No overload or dropped-frame events this session.";
            }

            var lines = new List<string> { $"Session health: {_events.Count} event(s)." };
            foreach (var e in _events)
            {
                lines.Add($"- {e.AtUtc:HH:mm:ss}Z · {DescribeKind(e.Kind)} · {e.PlainStatus}");
            }

            return string.Join(Environment.NewLine, lines);
        }
    }

    public void Reset()
    {
        lock (_sync)
        {
            ClearTransientUnlocked();
            _events.Clear();
        }
    }

    /// <summary>
    /// Clears streak, drop baseline, warm-up, and the active warning for a republish.
    /// Event history is kept for the post-stream summary.
    /// </summary>
    public void ResetTransientState()
    {
        lock (_sync)
        {
            ClearTransientUnlocked();
        }
    }

    private void ClearTransientUnlocked()
    {
        _window.Clear();
        _lowStreak = 0;
        _lowFreshStreak = 0;
        _freshWarning = false;
        _healthyStreak = 0;
        _lastDropFrames = null;
        _warmupRemaining = _warmupSamples;
        _activeWarning = null;
    }

    private StreamHealthObservation Snapshot(bool changed, StreamHealthWarning? announced)
        => changed
            ? new StreamHealthObservation(announced, true)
            : new StreamHealthObservation(_activeWarning, false);

    private bool TryRaise(
        StreamHealthKind kind,
        string plain,
        string action,
        string detail,
        out StreamHealthWarning warning)
    {
        if (_activeWarning?.Kind == kind &&
            string.Equals(_activeWarning.PlainStatus, plain, StringComparison.Ordinal))
        {
            warning = _activeWarning;
            return false;
        }

        warning = new StreamHealthWarning(kind, plain, action);
        _activeWarning = warning;
        _events.Add(new StreamHealthEvent(kind, DateTimeOffset.UtcNow, plain, action, detail));
        return true;
    }

    private enum SampleKind
    {
        Startup,
        Overload,
        LowFresh,
        Healthy
    }

    private readonly record struct WindowSample(TimeSpan At, long? Frame, long? OutTimeUs, PacedFrameCounts? Paced);

    private void RecordWindowSample(FfmpegProgressSnapshot snapshot, TimeSpan now)
    {
        var sample = new WindowSample(now, snapshot.Frame, snapshot.OutTimeUs, _pacedFrames?.Invoke());
        if (_window.Count > 0)
        {
            var last = _window[^1];
            // Counters going backwards mean a new encoder process or bridge.
            if (now < last.At ||
                sample.Frame < last.Frame ||
                sample.OutTimeUs < last.OutTimeUs ||
                sample.Paced?.Fresh < last.Paced?.Fresh)
            {
                _window.Clear();
            }
        }

        _window.Add(sample);
        // Keep one sample at or before the window start as the baseline.
        while (_window.Count > 2 && now - _window[1].At >= WindowLength)
        {
            _window.RemoveAt(0);
        }
    }

    private SampleKind Classify(FfmpegProgressSnapshot snapshot, out string detail, out bool severeRepeats)
    {
        severeRepeats = false;
        var speedKnown = TryParseSpeed(snapshot.Speed, out var speed);
        var fpsKnown = snapshot.Fps is double;
        var fps = fpsKnown ? snapshot.Fps!.Value : 0;
        var stuck = (!fpsKnown || fps <= 0.0001) && !speedKnown;

        var first = _window[0];
        var last = _window[^1];
        var span = last.At - first.At;
        var rolling = false;
        long fresh = 0, repeated = 0, skipped = 0;
        var outputFps = double.NaN;
        if (!stuck && span >= MinimumWindow)
        {
            var seconds = span.TotalSeconds;
            if (first.Frame is long f0 && last.Frame is long f1)
            {
                fps = (f1 - f0) / seconds;
                fpsKnown = true;
                rolling = true;
            }

            if (first.OutTimeUs is long t0 && last.OutTimeUs is long t1)
            {
                speed = (t1 - t0) / 1_000_000.0 / seconds;
                speedKnown = true;
                rolling = true;
            }

            if (first.Paced is { } p0 && last.Paced is { } p1)
            {
                fresh = p1.Fresh - p0.Fresh;
                repeated = p1.Repeated - p0.Repeated;
                skipped = p1.Skipped - p0.Skipped;
                var slots = fresh + repeated + skipped;
                if (slots > 0)
                {
                    // Skipped slots already lower FFmpeg's rate; only repeats hide in it.
                    var written = fresh + repeated;
                    outputFps = fpsKnown ? fps : double.NaN;
                    fps = fpsKnown && written > 0
                        ? fps * fresh / written
                        : fresh / seconds;
                    fpsKnown = true;
                    rolling = true;
                }
            }
        }

        var fpsLow = fpsKnown && fps < _targetFps * FpsFloorRatio;
        var speedLow = speedKnown && speed < SpeedFloor;
        var lowFresh = false;
        if (_tolerateRepeats && !stuck && !speedLow && repeated > 0 &&
            outputFps >= _targetFps * FpsFloorRatio)
        {
            // The encoder keeps up; only the share of new frames is in question.
            fps = _targetFps * fresh / (fresh + repeated + skipped);
            var holding = _freshWarning && _activeWarning is not null;
            fpsLow = severeRepeats = fps < _targetFps * SevereFreshFpsFloorRatio;
            lowFresh = !fpsLow && fps < _targetFps * (holding ? FreshFpsRecoveryRatio : FreshFpsFloorRatio);
        }

        detail = string.Empty;
        if (!stuck && !fpsLow && !speedLow && !lowFresh)
        {
            return SampleKind.Healthy;
        }

        var trigger = stuck ? "no_output" : lowFresh ? "fresh_fps" : fpsLow && speedLow ? "fps+speed" : fpsLow ? "fps" : "speed";
        var cumulativeSpeed = TryParseSpeed(snapshot.Speed, out var parsed) ? FormatSpeed(parsed) : "n/a";
        detail = $"trigger={trigger} fps={Format(fpsKnown ? fps : null)} target={Format(_targetFps)} " +
            $"speed={(speedKnown ? FormatSpeed(speed) : "n/a")} " +
            $"window={(rolling ? Format(span.TotalSeconds) + "s" : "cumulative")} " +
            $"cumulative_fps={Format(snapshot.Fps)} cumulative_speed={cumulativeSpeed} " +
            $"fresh={fresh} repeated={repeated} skipped={skipped}";
        return stuck ? SampleKind.Startup : lowFresh ? SampleKind.LowFresh : SampleKind.Overload;
    }

    private static string FormatSpeed(double speed)
        => speed.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + "x";

    private static bool TryReadDropFrames(FfmpegProgressSnapshot snapshot, out long drops)
    {
        drops = 0;
        if (!snapshot.Raw.TryGetValue("drop_frames", out var raw) ||
            string.IsNullOrWhiteSpace(raw) ||
            raw.Equals("N/A", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return long.TryParse(raw, out drops);
    }

    private static bool TryParseSpeed(string? speed, out double value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(speed) ||
            speed.Equals("N/A", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var trimmed = speed.Trim();
        if (trimmed.EndsWith('x') || trimmed.EndsWith('X'))
        {
            trimmed = trimmed[..^1];
        }

        return double.TryParse(
            trimmed,
            System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture,
            out value);
    }

    private static string Format(double? fps)
        => fps is null
            ? "n/a"
            : fps.Value.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);

    private static string DescribeKind(StreamHealthKind kind) => kind switch
    {
        StreamHealthKind.EncoderOverload => "overload",
        StreamHealthKind.DroppedFrames => "dropped frames",
        StreamHealthKind.StepDownApplied => "stepped down",
        _ => kind.ToString()
    };
}
