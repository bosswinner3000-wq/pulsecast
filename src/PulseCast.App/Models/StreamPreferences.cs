using PulseCast.App.Services;

namespace PulseCast.App.Models;

/// <summary>
/// Allowlisted non-secret values persisted to disk. Stream keys stay ephemeral in-session only.
/// </summary>
public sealed class StreamPreferences
{
    public string ServerUrl { get; set; } = "rtmp://localhost/live";
    public string Encoder { get; set; } = "x264";
    public int BitrateKbps { get; set; } = 6000;
    public string Destination { get; set; } = OutputDestination.LocalTest;
    public bool RecordLocally { get; set; }
    public string? LocalRecordingPath { get; set; }
    /// <summary>Milestone 5.2 Also send to destination label (never includes the also stream key).</summary>
    public string AlsoSendTo { get; set; } = DualOutput.Off;
    public string AlsoServerUrl { get; set; } = string.Empty;
    public DateTime? LastSavedUtc { get; set; }
}
