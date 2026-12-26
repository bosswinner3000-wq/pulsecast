using PulseCast.App.Services;

namespace PulseCast.App.Models;

/// <summary>
/// Allowlisted non-secret values persisted to disk. Stream keys stay ephemeral in-session only.
/// </summary>
public sealed class StreamPreferences
{
    public string ServerUrl { get; set; } = "rtmp://localhost/live";
    public string Encoder { get; set; } = "Auto";
    public int BitrateKbps { get; set; } = 6000;
    public string Destination { get; set; } = OutputDestination.LocalTest;
    public string Platform { get; set; } = StreamingPlatform.LocalTest;
    public bool AdvancedSettingsVisible { get; set; }
    public bool FirstRunCompleted { get; set; }
    public bool RecordLocally { get; set; }
    public string? LocalRecordingPath { get; set; }
    public bool TlsVerify { get; set; } = true;
    public string? TlsCaFilePath { get; set; }
    public DateTime? LastSavedUtc { get; set; }
}
