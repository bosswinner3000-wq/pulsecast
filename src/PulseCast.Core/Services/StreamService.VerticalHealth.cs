using PulseCast.App.Capture;

namespace PulseCast.App.Services;

/// <summary>Health and load of the vertical (Also send to) encoder.</summary>
public sealed partial class StreamService
{
    internal const string VerticalOverloadStatus = "Your PC is having trouble keeping up with the vertical video.";
    internal const string VerticalDropStatus = "Your vertical video is getting choppy.";

    private readonly object _verticalHealthGate = new();
    private volatile VerticalSession? _verticalHealth;
    private readonly Queue<StreamHealthWarning?> _healthNotices = new();
    private bool _notifyingHealth;

    private sealed class VerticalSession(double targetFps)
    {
        public readonly StreamHealthMonitor Monitor = new(targetFps);
        public readonly VerticalEncoderLoad Load = new();
        public object? Encoder;
    }

    /// <summary>Latest progress from the vertical encoder, or null when there is none.</summary>
    public FfmpegProgressSnapshot? LastVerticalProgress { get; private set; }

    /// <summary>Vertical encoder load for the current or last session.</summary>
    public VerticalEncoderStats? VerticalEncoderLoad => _verticalHealth?.Load.Snapshot();

    /// <summary>The main encoder's warning wins when both are active.</summary>
    internal StreamHealthWarning? ActiveHealthWarning => _healthMonitor.ActiveWarning ?? VerticalWarning();

    private void BeginVerticalHealth(double targetFps)
    {
        var session = new VerticalSession(targetFps);
        session.Monitor.UsePacedFrames(() => _captureBridge?.Compositor.Telemetry is { } t
            ? new PacedFrameCounts(t.FreshFrames, t.RepeatedFrames, t.SkippedFrames)
            : null);
        lock (_verticalHealthGate)
        {
            _verticalHealth = session;
            LastVerticalProgress = null;
        }
    }

    /// <summary>Each vertical encoder process gets its own parser and a fresh warm-up.</summary>
    internal (FfmpegProgressParser Parser, Action Ended) BeginVerticalEncoder()
    {
        var parser = new FfmpegProgressParser();
        if (_verticalHealth is not { } session) return (parser, static () => { });

        var encoder = new object();
        lock (_verticalHealthGate)
        {
            session.Encoder = encoder;
            session.Load.EncoderStarted();
            ClearVerticalWarning(session);
            LastVerticalProgress = null;
        }

        FlushHealthNotices();
        ReportRecorder?.UseVerticalLoad(session.Load);
        parser.ProgressUpdated += snapshot =>
        {
            try
            {
                lock (_verticalHealthGate)
                {
                    if (!ReferenceEquals(_verticalHealth, session) || !ReferenceEquals(session.Encoder, encoder)) return;
                    LastVerticalProgress = snapshot;
                    session.Load.Observe(snapshot);
                    if (_captureBridge is { } bridge) bridge.Compositor.Telemetry.VerticalEncoder = session.Load;
                    if (session.Monitor.Observe(snapshot).Changed) PublishCombinedHealth();
                }

                FlushHealthNotices();
            }
            catch
            {
                // Keep draining so the vertical encoder never blocks on a full pipe.
            }
        };

        return (parser, () =>
        {
            try
            {
                lock (_verticalHealthGate)
                {
                    if (!ReferenceEquals(_verticalHealth, session) || !ReferenceEquals(session.Encoder, encoder)) return;
                    session.Encoder = null;
                    ClearVerticalWarning(session);
                }

                FlushHealthNotices();
            }
            catch
            {
                // A health listener must not fault the drain.
            }
        });
    }

    private void ClearVerticalWarning(VerticalSession session)
    {
        var had = session.Monitor.ActiveWarning is not null;
        session.Monitor.ResetTransientState();
        if (had) PublishCombinedHealth();
    }

    private void PublishCombinedHealth()
    {
        var warning = ActiveHealthWarning;
        if (Equals(warning, LastHealthWarning)) return;
        LastHealthWarning = warning;
        _healthNotices.Enqueue(warning);
    }

    private void PublishPrimaryHealth(StreamHealthWarning? warning)
    {
        lock (_verticalHealthGate)
        {
            var shown = warning ?? VerticalWarning();
            LastHealthWarning = shown;
            _healthNotices.Enqueue(shown);
        }

        FlushHealthNotices();
    }

    /// <summary>Delivers changes in order without holding the lock inside listeners.</summary>
    private void FlushHealthNotices()
    {
        lock (_verticalHealthGate)
        {
            if (_notifyingHealth || _healthNotices.Count == 0) return;
            _notifyingHealth = true;
        }

        while (true)
        {
            StreamHealthWarning? next;
            lock (_verticalHealthGate)
            {
                if (!_healthNotices.TryDequeue(out next))
                {
                    _notifyingHealth = false;
                    return;
                }
            }

            try
            {
                HealthChanged?.Invoke(next);
            }
            catch
            {
                lock (_verticalHealthGate)
                {
                    _notifyingHealth = false;
                    _healthNotices.Clear();
                }

                throw;
            }
        }
    }

    private StreamHealthWarning? VerticalWarning() =>
        _verticalHealth?.Monitor.ActiveWarning is { } w
            ? w with { PlainStatus = VerticalStatus(w.Kind, w.PlainStatus) }
            : null;

    private static string VerticalStatus(StreamHealthKind kind, string fallback) => kind switch
    {
        StreamHealthKind.EncoderOverload => VerticalOverloadStatus,
        StreamHealthKind.DroppedFrames => VerticalDropStatus,
        _ => fallback
    };

    /// <summary>Only called from the user's step-down click.</summary>
    private void ApplyVerticalStepDown(StepDownResult result)
    {
        if (_verticalHealth is not { } session) return;
        lock (_verticalHealthGate)
        {
            // Clears the vertical warning the same way; its duplicate event is filtered out.
            session.Monitor.ApplyStepDown(result.PreviousBitrateKbps, Validation.StreamConfigValidator.MinBitrateKbps);
        }

        if (_alsoConfig is { } also && !VerticalRecording.IsRecordingLane(also))
        {
            also.BitrateKbps = result.NewBitrateKbps;
        }
    }

    private IReadOnlyList<StreamHealthEvent> SessionHealthEvents()
    {
        var events = _healthMonitor.Events;
        if (_verticalHealth is not { } session) return events;
        var vertical = session.Monitor.Events
            .Where(e => e.Kind != StreamHealthKind.StepDownApplied)
            .Select(e => e with { PlainStatus = VerticalStatus(e.Kind, e.PlainStatus), Detail = "lane=vertical " + e.Detail })
            .ToArray();
        return vertical.Length == 0 ? events : events.Concat(vertical).OrderBy(e => e.AtUtc).ToArray();
    }

    private string BuildSessionHealthSummary()
    {
        var summary = _healthMonitor.BuildPostStreamSummary();
        var events = SessionHealthEvents();
        if (events.Count == _healthMonitor.Events.Count) return summary;
        var lines = new List<string> { $"Session health: {events.Count} event(s)." };
        foreach (var e in events)
        {
            var kind = e.Kind switch
            {
                StreamHealthKind.EncoderOverload => "overload",
                StreamHealthKind.DroppedFrames => "dropped frames",
                StreamHealthKind.StepDownApplied => "stepped down",
                _ => e.Kind.ToString()
            };
            lines.Add($"- {e.AtUtc:HH:mm:ss}Z · {kind} · {e.PlainStatus}");
        }

        return string.Join(Environment.NewLine, lines);
    }
}
