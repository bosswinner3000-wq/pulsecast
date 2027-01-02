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

/// <summary>
/// Detects encoder overload / dropped frames from FFmpeg <c>-progress</c> snapshots
/// while live. Thresholds are predeclared:
/// <list type="bullet">
/// <item>FPS below 85% of target for <see cref="ConsecutiveNeeded"/> samples → overload</item>
/// <item>Parsed speed below 0.90 for the same streak → overload</item>
/// <item>Rising <c>drop_frames</c> by ≥30 between samples → dropped frames</item>
/// <item><c>drop_frames</c> staying at 0 (or any delta below the threshold) does not skip fps/speed</item>
/// <item>The first <see cref="WarmupSamples"/> progress samples are ignored for fps/speed and drop deltas. FFmpeg's cumulative fps/speed ramp at a healthy start (and after reconnect) otherwise looks like overload. Those samples still set the <c>drop_frames</c> baseline.</item>
/// <item>An active warning clears after <see cref="RecoverySamples"/> healthy samples</item>
/// </list>
/// Quality is never changed silently — callers must invoke <see cref="ApplyStepDown"/>.
/// Shared fields are guarded so stdout drain, the UI step-down, and the post-stream summary can overlap.
/// </summary>
public sealed class StreamHealthMonitor
{
    public const double FpsFloorRatio = 0.85;
    public const double SpeedFloor = 0.90;
    public const long DropFramesDeltaThreshold = 30;
    public const double StepDownFactor = 0.75;
    /// <summary>
    /// First progress samples skipped after start and after reconnect.
    /// Ten samples is about 5 seconds at FFmpeg's 0.5 s progress cadence.
    /// Calibrated on a 720p libx264 ramp that stayed under 0.90x for nine samples.
    /// Synthetic 720p and 1080p h264_mf encodes stayed above 1.0x, so the count is unchanged.
    /// </summary>
    public const int DefaultWarmupSamples = 10;

    private readonly object _sync = new();
    private readonly double _targetFps;
    private readonly int _warmupSamples;
    private readonly List<StreamHealthEvent> _events = new();
    private int _lowStreak;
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

    public StreamHealthObservation Observe(FfmpegProgressSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        lock (_sync)
        {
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

            var kind = Classify(snapshot);
            if (kind == SampleKind.Startup)
            {
                kind = SampleKind.Overload;
            }

            if (kind == SampleKind.Overload)
            {
                _healthyStreak = 0;
                _lowStreak++;
                if (_lowStreak >= ConsecutiveNeeded &&
                    TryRaise(
                        StreamHealthKind.EncoderOverload,
                        "Encoder looks overloaded — output is falling behind.",
                        "Lower video quality",
                        $"fps={Format(snapshot.Fps)} target={_targetFps:0.#} speed={snapshot.Speed ?? "n/a"} streak={_lowStreak}",
                        out var overloadWarning))
                {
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
            if (_activeWarning is not null && _healthyStreak >= RecoverySamples)
            {
                _activeWarning = null;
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
        _lowStreak = 0;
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
        Healthy
    }

    private SampleKind Classify(FfmpegProgressSnapshot snapshot)
    {
        var speedKnown = TryParseSpeed(snapshot.Speed, out var speed);
        var fpsKnown = snapshot.Fps is double;
        var fps = fpsKnown ? snapshot.Fps!.Value : 0;

        // After the sample-count warm-up, fps=0 with speed=N/A is a stuck encode.
        if ((!fpsKnown || fps <= 0.0001) && !speedKnown)
        {
            return SampleKind.Startup;
        }

        var fpsLow = fpsKnown && fps < _targetFps * FpsFloorRatio;
        var speedLow = speedKnown && speed < SpeedFloor;
        return fpsLow || speedLow ? SampleKind.Overload : SampleKind.Healthy;
    }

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
