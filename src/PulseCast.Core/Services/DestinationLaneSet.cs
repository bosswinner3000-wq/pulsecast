namespace PulseCast.App.Services;

/// <summary>
/// Per-destination status for Milestone 5.2. One lane failing or reconnecting
/// must not force the other lane to stop.
/// </summary>
public sealed class DestinationLaneSet : IDisposable
{
    public DestinationLaneState Primary { get; }

    public DestinationLaneSet()
    {
        Primary = new DestinationLaneState(DestinationLaneId.Primary);
        Primary.Changed += OnLaneChanged;
    }

    public DestinationLaneState? Also { get; private set; }

    public bool DualEnabled => Also is not null;

    public bool AnyRunning =>
        Primary.Status == StreamStatus.Running
        || Also?.Status == StreamStatus.Running;

    public bool AnyBusy =>
        IsBusy(Primary.Status) || (Also is not null && IsBusy(Also.Status));

    /// <summary>
    /// Session-level rollup for the legacy single status light.
    /// A running peer keeps the session Running even while the other lane fails or reconnects.
    /// </summary>
    public StreamStatus AggregateStatus
    {
        get
        {
            if (Primary.Status == StreamStatus.Starting
                || Also?.Status == StreamStatus.Starting)
            {
                return StreamStatus.Starting;
            }

            if (AnyRunning)
            {
                return StreamStatus.Running;
            }

            if (Primary.Status == StreamStatus.Reconnecting
                || Also?.Status == StreamStatus.Reconnecting)
            {
                return StreamStatus.Reconnecting;
            }

            if (Primary.Status == StreamStatus.Failed
                || Also?.Status == StreamStatus.Failed)
            {
                return StreamStatus.Failed;
            }

            return StreamStatus.Stopped;
        }
    }

    public event Action? Changed;

    public void EnableAlso(string destinationLabel)
    {
        Also = new DestinationLaneState(DestinationLaneId.AlsoSendTo)
        {
            DestinationLabel = destinationLabel
        };
        Also.Changed += OnLaneChanged;
        Changed?.Invoke();
    }

    public void DisableAlso()
    {
        if (Also is null)
        {
            return;
        }

        Also.Changed -= OnLaneChanged;
        Also = null;
        Changed?.Invoke();
    }

    public void ResetAllStopped()
    {
        Primary.Reset(StreamStatus.Stopped);
        Also?.Reset(StreamStatus.Stopped);
    }

    public void Dispose()
    {
        Primary.Changed -= OnLaneChanged;
        if (Also is not null)
        {
            Also.Changed -= OnLaneChanged;
        }
    }

    private void OnLaneChanged() => Changed?.Invoke();

    private static bool IsBusy(StreamStatus status) =>
        status is StreamStatus.Starting or StreamStatus.Running or StreamStatus.Reconnecting;
}

/// <summary>One publish destination's status, canvas, and last failure.</summary>
public sealed class DestinationLaneState
{
    public DestinationLaneState(DestinationLaneId id)
    {
        Id = id;
        Canvas = DualOutput.CanvasForLane(id);
        DestinationLabel = id == DestinationLaneId.Primary ? "Primary" : DualOutput.AlsoSendToLabel;
    }

    public DestinationLaneId Id { get; }

    public OutputCanvas Canvas { get; }

    public string DestinationLabel { get; set; }

    public StreamStatus Status { get; private set; } = StreamStatus.Stopped;

    public string? LastFailure { get; private set; }

    /// <summary>Outcome of this lane's recording, such as where the file was saved.</summary>
    public string? RecordingNote { get; private set; }

    internal void SetRecordingNote(string? note)
    {
        RecordingNote = note;
        Changed?.Invoke();
    }

    public event Action? Changed;

    public void SetStatus(StreamStatus status)
    {
        Status = status;
        if (status is StreamStatus.Running or StreamStatus.Starting or StreamStatus.Reconnecting)
        {
            LastFailure = null;
        }

        Changed?.Invoke();
    }

    public void SetFailed(string message)
    {
        LastFailure = message;
        Status = StreamStatus.Failed;
        Changed?.Invoke();
    }

    public void Reset(StreamStatus status = StreamStatus.Stopped)
    {
        Status = status;
        LastFailure = null;
        Changed?.Invoke();
    }

    public string StatusLine()
    {
        var line = BaseStatusLine();
        return string.IsNullOrWhiteSpace(RecordingNote) ? line : $"{line} — {RecordingNote}";
    }

    private string BaseStatusLine()
    {
        var canvas = Canvas == OutputCanvas.Landscape ? "Landscape" : "Vertical";
        var label = string.IsNullOrWhiteSpace(DestinationLabel) ? Id.ToString() : DestinationLabel;
        return Status switch
        {
            StreamStatus.Starting => $"{label} ({canvas}): Starting…",
            StreamStatus.Running => $"{label} ({canvas}): Running",
            StreamStatus.Reconnecting => $"{label} ({canvas}): Reconnecting…",
            StreamStatus.Failed => string.IsNullOrWhiteSpace(LastFailure)
                ? $"{label} ({canvas}): Failed"
                : $"{label} ({canvas}): Failed — {LastFailure}",
            _ => $"{label} ({canvas}): Stopped"
        };
    }
}
