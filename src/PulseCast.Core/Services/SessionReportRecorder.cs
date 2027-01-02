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
        public StreamStatus Last = StreamStatus.Starting;
        public bool Ran;
        public bool Failed;
        public int Reconnects;
        public double FpsSum;
        public int FpsCount;
        public long? Drops;
        public long DropsBeforeReconnect;
        public long DropsCurrent;
        public long? CaptureDrops;
        public double? P95;
    }

    public void Begin(params string?[] secrets)
    {
        _reports.RememberSecrets(secrets);
        lock (_gate) _session = new Session();
    }

    public void Observe(FfmpegProgressSnapshot snapshot)
    {
        lock (_gate)
        {
            if (_session is not { } s) return;
            if (snapshot.Fps is > 0 and var fps && double.IsFinite(fps))
            {
                s.FpsSum += fps;
                s.FpsCount++;
            }

            if (snapshot.Raw.TryGetValue("drop_frames", out var raw)
                && long.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var drops))
            {
                // FFmpeg restarts its counter on every relaunch.
                if (drops < s.DropsCurrent) s.DropsBeforeReconnect += s.DropsCurrent;
                s.DropsCurrent = drops;
                s.Drops = s.DropsBeforeReconnect + drops;
            }
        }
    }

    public void CaptureFinished(PipelineTelemetry? telemetry, CopyAccounting copies)
    {
        try
        {
            var p95 = telemetry?.PercentilePipelineLatencyMs(0.95);
            lock (_gate)
            {
                if (_session is not { } s) return;
                s.CaptureDrops = copies.DroppedVideoFrames;
                s.P95 = p95 > 0 ? p95 : null;
            }
        }
        catch
        {
            // Reports must not disturb teardown.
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
                if (status == StreamStatus.Reconnecting && s.Last != status) s.Reconnects++;
                if (status == StreamStatus.Failed) s.Failed = true;
                s.Last = status;

                if (status is not (StreamStatus.Stopped or StreamStatus.Failed)) return;
                if (status == StreamStatus.Failed && captureStillOpen) return;

                _session = null;
                if (!s.Ran) return;
                var summary = new PerformanceSummary(
                    encoder, s.Failed, s.Clock.Elapsed.TotalSeconds,
                    s.FpsCount > 0 ? s.FpsSum / s.FpsCount : null,
                    s.Drops, s.CaptureDrops, s.P95, s.Reconnects);
                _pendingWrite = _pendingWrite.ContinueWith(
                    _ => _reports.WritePerformance(summary), TaskScheduler.Default);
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
