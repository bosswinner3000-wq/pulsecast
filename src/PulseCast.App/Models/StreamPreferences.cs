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

    /// <summary>Milestone 5.3 — off until enabled.</summary>
    public bool ReplayBufferEnabled { get; set; }
    public int ReplayBufferSeconds { get; set; } = ReplayBuffer.DefaultSeconds;
    public bool VirtualCameraEnabled { get; set; }
    public bool StudioModeEnabled { get; set; }
    public string StudioTransition { get; set; } = "Cut";
    public string HotkeyGoLive { get; set; } = "F9";
    public string HotkeyStop { get; set; } = "F10";
    public string HotkeyMute { get; set; } = "F8";
    public string HotkeyLayoutSwitch { get; set; } = "F7";

    public DateTime? LastSavedUtc { get; set; }
}
