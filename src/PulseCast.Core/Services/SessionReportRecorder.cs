using System.Diagnostics;
using System.Globalization;
using PulseCast.App.Capture;

namespace PulseCast.App.Services;

/// <summary>Collects numbers for one session at a time and writes a report when it ends.</summary>
internal sealed class SessionReportRecorder
{
    private readonly LocalReports _reports;
    private readonly object _gate = new();
    private Session? _session;
    private Task _pendingWrite = Task.CompletedTask;

    public SessionReportRecorder(LocalReports reports) => _reports = reports;

    private sealed class Session
    {
        public readonly Stopwatch Clock = Stopwatch.StartNew();
        public readonly List<double> Latency = [];
        public StreamStatus Primary;
        public StreamStatus Also;
        public bool Ran;
        public bool Failed;
        public bool LaneFailed;
        public int Reconnects;
        public double FramesEarlier;
        public double SecondsEarlier;
        public double Frames;
        public double Seconds;
        public long? Drops;
        public long DropsEarlier;
        public long DropsCurrent;
        public long? CaptureDrops;
        public VerticalEncoderLoad? Vertical;
    }

    public void Begin(params string?[] secrets)
    {
        _reports.RememberSecrets(secrets);
        lock (_gate) _session = new Session();
    }

    /// <summary>A new encoder process starts its drop counter at zero.</summary>
    public void EncoderStarted()
    {
        lock (_gate)
        {
            if (_session is not { } s) return;
            s.DropsEarlier += s.DropsCurrent;
            s.DropsCurrent = 0;
            s.FramesEarlier += s.Frames;
            s.SecondsEarlier += s.Seconds;
            s.Frames = s.Seconds = 0;
        }
    }

    public void Observe(FfmpegProgressSnapshot snapshot)
    {
        lock (_gate)
        {
            if (_session is not { } s) return;
            if (snapshot.Fps is > 0 and var fps && double.IsFinite(fps))
            {
                // FFmpeg's fps is already an average since that process started.
                s.Frames = snapshot.Frame is > 0 and var frames ? frames : fps;
                s.Seconds = s.Frames / fps;
            }

            if (snapshot.Raw.TryGetValue("drop_frames", out var raw)
                && long.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var drops))
            {
                s.DropsCurrent = drops;
                s.Drops = s.DropsEarlier + drops;
            }
        }
    }

    public void UseVerticalLoad(VerticalEncoderLoad load)
    {
        lock (_gate)
        {
            if (_session is { } s) s.Vertical = load;
        }
    }

    /// <summary>The overall status hides one destination's trouble while the other stays live.</summary>
    public void ObserveLanes(StreamStatus primary, StreamStatus also)
    {
        lock (_gate)
        {
            if (_session is not { } s) return;
            if (primary == StreamStatus.Reconnecting && s.Primary != primary) s.Reconnects++;
            if (also == StreamStatus.Reconnecting && s.Also != also) s.Reconnects++;
            s.LaneFailed |= primary == StreamStatus.Failed || also == StreamStatus.Failed;
            s.Primary = primary;
            s.Also = also;
        }
    }

    /// <summary>Keeps latency from a capture bridge that a reconnect replaces.</summary>
    public void KeepLatency(PipelineTelemetry telemetry)
    {
        lock (_gate)
        {
            if (_session is { } s) telemetry.CopyPipelineSamplesTo(s.Latency);
        }
    }

    public void CaptureFinished(PipelineTelemetry? telemetry, CopyAccounting copies)
    {
        lock (_gate)
        {
            if (_session is not { } s) return;
            s.CaptureDrops = copies.DroppedVideoFrames;
            telemetry?.CopyPipelineSamplesTo(s.Latency);
        }
    }

    /// <summary>
    /// <paramref name="captureStillOpen"/> is true when a fault reports Failed before capture
    /// is torn down; the report then waits for the Stopped that follows.
    /// </summary>
    public void OnStatus(StreamStatus status, string? encoder, bool captureStillOpen)
    {
        try
        {
            lock (_gate)
            {
                if (_session is not { } s) return;
                if (status == StreamStatus.Running) s.Ran = true;
                if (status == StreamStatus.Failed) s.Failed = true;

                if (status is not (StreamStatus.Stopped or StreamStatus.Failed)) return;
                if (status == StreamStatus.Failed && captureStillOpen) return;

                _session = null;
                if (!s.Ran) return;
                var summary = new PerformanceSummary(
                    encoder, s.Failed, s.Clock.Elapsed.TotalSeconds,
                    s.SecondsEarlier + s.Seconds > 0
                        ? (s.FramesEarlier + s.Frames) / (s.SecondsEarlier + s.Seconds) : null,
                    s.Drops, s.CaptureDrops, null, s.Reconnects, s.LaneFailed, s.Vertical?.Snapshot());
                var latency = s.Latency;
                _pendingWrite = _pendingWrite.ContinueWith(
                    _ => _reports.WritePerformance(latency.Count > 0
                        ? summary with { P95LatencyMs = PipelineTelemetry.P95(latency) }
                        : summary),
                    TaskScheduler.Default);
            }
        }
        catch
        {
            // Reports must not disturb the session.
        }
    }

    /// <summary>Gives a queued report a moment to finish before the process exits.</summary>
    public bool Flush(TimeSpan limit)
    {
        Task pending;
        lock (_gate) pending = _pendingWrite;
        return pending.Wait(limit);
    }
}
