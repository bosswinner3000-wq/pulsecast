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
    string Explanation);

/// <summary>
/// Detects encoder overload / dropped frames from FFmpeg <c>-progress</c> snapshots
/// while live. Thresholds are predeclared (not assumed from telemetry that is not yet
/// merged from 1.4 PipelineTelemetry):
/// <list type="bullet">
/// <item>FPS below 85% of target for <see cref="ConsecutiveNeeded"/> samples → overload</item>
/// <item>Parsed speed below 0.90 for the same streak → overload</item>
/// <item>Rising <c>drop_frames</c> by ≥30 between samples → dropped frames</item>
/// </list>
/// Quality is never changed silently — callers must invoke <see cref="ApplyStepDown"/>.
/// </summary>
public sealed class StreamHealthMonitor
{
    public const double FpsFloorRatio = 0.85;
    public const double SpeedFloor = 0.90;
    public const long DropFramesDeltaThreshold = 30;
    public const double StepDownFactor = 0.75;

    private readonly double _targetFps;
    private int _lowStreak;
    private long? _lastDropFrames;
    private StreamHealthWarning? _activeWarning;

    public StreamHealthMonitor(double targetFps = 30, int consecutiveNeeded = 3)
    {
        _targetFps = targetFps > 0 ? targetFps : 30;
        ConsecutiveNeeded = consecutiveNeeded < 1 ? 1 : consecutiveNeeded;
        Events = new List<StreamHealthEvent>();
    }

    public int ConsecutiveNeeded { get; }

    public IList<StreamHealthEvent> Events { get; }

    public StreamHealthWarning? ActiveWarning => _activeWarning;

    public StreamHealthWarning? Observe(FfmpegProgressSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var dropWarning = ObserveDropFrames(snapshot);
        if (dropWarning is not null)
        {
            return dropWarning;
        }

        var overloaded = IsOverloadSample(snapshot);
        if (overloaded)
        {
            _lowStreak++;
        }
        else
        {
            _lowStreak = 0;
        }

        if (_lowStreak < ConsecutiveNeeded)
        {
            return _activeWarning;
        }

        return Raise(
            StreamHealthKind.EncoderOverload,
            "Encoder looks overloaded — output is falling behind.",
            "Lower video quality",
            $"fps={Format(snapshot.Fps)} target={_targetFps:0.#} speed={snapshot.Speed ?? "n/a"} streak={_lowStreak}");
    }

    public StepDownResult ApplyStepDown(int currentBitrateKbps, int minBitrateKbps)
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

        var explanation =
            $"Stepped down Video quality from {previous} kbps to {next} kbps (one click; not automatic).";
        Events.Add(new StreamHealthEvent(
            StreamHealthKind.StepDownApplied,
            DateTimeOffset.UtcNow,
            explanation,
            SuggestedAction: string.Empty,
            Detail: explanation));
        _activeWarning = null;
        _lowStreak = 0;
        return new StepDownResult(previous, next, explanation);
    }

    public string BuildPostStreamSummary()
    {
        if (Events.Count == 0)
        {
            return "No overload or dropped-frame events this session.";
        }

        var lines = new List<string> { $"Session health: {Events.Count} event(s)." };
        foreach (var e in Events)
        {
            lines.Add($"- {e.AtUtc:HH:mm:ss}Z · {DescribeKind(e.Kind)} · {e.PlainStatus}");
        }

        return string.Join(Environment.NewLine, lines);
    }

    public void Reset()
    {
        _lowStreak = 0;
        _lastDropFrames = null;
        _activeWarning = null;
        Events.Clear();
    }

    private StreamHealthWarning? ObserveDropFrames(FfmpegProgressSnapshot snapshot)
    {
        if (!TryReadDropFrames(snapshot, out var drops))
        {
            return null;
        }

        if (_lastDropFrames is long prior)
        {
            var delta = drops - prior;
            _lastDropFrames = drops;
            if (delta >= DropFramesDeltaThreshold)
            {
                return Raise(
                    StreamHealthKind.DroppedFrames,
                    "Frames are being dropped under load.",
                    "Lower video quality",
                    $"drop_frames={drops} delta={delta}");
            }

            return _activeWarning;
        }

        _lastDropFrames = drops;
        return null;
    }

    private bool IsOverloadSample(FfmpegProgressSnapshot snapshot)
    {
        var fpsLow = snapshot.Fps is double fps && fps < _targetFps * FpsFloorRatio;
        var speedLow = TryParseSpeed(snapshot.Speed, out var speed) && speed < SpeedFloor;
        return fpsLow || speedLow;
    }

    private StreamHealthWarning Raise(
        StreamHealthKind kind,
        string plain,
        string action,
        string detail)
    {
        var warning = new StreamHealthWarning(kind, plain, action);
        if (_activeWarning?.Kind == kind &&
            string.Equals(_activeWarning.PlainStatus, plain, StringComparison.Ordinal))
        {
            return _activeWarning;
        }

        _activeWarning = warning;
        Events.Add(new StreamHealthEvent(kind, DateTimeOffset.UtcNow, plain, action, detail));
        return warning;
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
