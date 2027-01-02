using PulseCast.App.Services;

namespace PulseCast.App.Models;

/// <summary>
/// Allowlisted non-secret values persisted to disk. Stream keys stay out of this file.
/// Optional reuse stores keys only in DPAPI-encrypted blobs, never here.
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
    /// <summary>Milestone 5.5 — off until the user opts in. The key itself is never stored here.</summary>
    public bool SaveKeyForReuse { get; set; }
    /// <summary>Milestone 5.5 — off until the user opts in. The also-send-to key is never stored here.</summary>
    public bool SaveAlsoKeyForReuse { get; set; }
    public bool RecordLocally { get; set; }
    public string? LocalRecordingPath { get; set; }
    /// <summary>Milestone 5.2 Also send to destination label (never includes the also stream key).</summary>
    public string AlsoSendTo { get; set; } = DualOutput.Off;
    public string AlsoServerUrl { get; set; } = string.Empty;
    public bool TlsVerify { get; set; } = true;
    public string? TlsCaFilePath { get; set; }
    /// <summary>The SRT server used a passphrase. The passphrase itself is never stored here.</summary>
    public bool SrtEncryptionRequired { get; set; }
    public bool AlsoSrtEncryptionRequired { get; set; }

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
    public string HotkeySaveReplay { get; set; } = "F11";
    public string HotkeyTake { get; set; } = "F6";

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public SoundPreferences? Sound { get; set; }

    public DateTime? LastSavedUtc { get; set; }
}
