using PulseCast.App.Capture;
using PulseCast.App.Services;

namespace PulseCast.App.Models;

/// <summary>
/// Full in-memory session configuration. <see cref="StreamKey"/> is never written to
/// <c>pulsecast.json</c>. Optional reuse uses DPAPI-encrypted storage only.
/// </summary>
public sealed class StreamConfig
{
    public string ServerUrl { get; set; } = "rtmp://localhost/live";
    public string StreamKey { get; set; } = string.Empty;
    /// <summary>User request: Auto, NVENC, QSV, AMF, or Windows. Fresh sessions default to Auto.</summary>
    public string Encoder { get; set; } = "Auto";

    /// <summary>
    /// Optional pre-resolved FFmpeg codec id (e.g. h264_mf). When set, Start skips the encoder probe
    /// — used by unit tests and callers that already selected a concrete encoder.
    /// When null, <see cref="FfmpegCommandBuilder"/> maps <see cref="Encoder"/> labels directly.
    /// </summary>
    public string? ResolvedFfmpegEncoder { get; set; }

    public CompositionMode CompositionMode { get; set; } = CompositionMode.Letterbox;
    public int BitrateKbps { get; set; } = 6000;

    /// <summary>Synthetic lavfi (1.2) or Windows capture pipes (1.3).</summary>
    public CaptureInputKind InputKind { get; set; } = CaptureInputKind.Synthetic;

    /// <summary>Consent-bound WGC display name from the picker (not a secret).</summary>
    public string? CaptureSourceDisplayName { get; set; }

    /// <summary>WASAPI microphone id, or null/@default/mic for console default.</summary>
    public string? MicrophoneDeviceId { get; set; }

    /// <summary>WASAPI loopback render id, or null/@default/loopback for console default.</summary>
    public string? LoopbackDeviceId { get; set; }

    /// <summary>Rawvideo size when <see cref="InputKind"/> is WindowsCapture.</summary>
    public int CaptureWidth { get; set; } = 1280;

    /// <summary>Rawvideo size when <see cref="InputKind"/> is WindowsCapture.</summary>
    public int CaptureHeight { get; set; } = 720;

    /// <summary>Named pipe path for BGRA frames (set by StreamService before launch).</summary>
    public string? CaptureVideoPipePath { get; set; }

    /// <summary>Named pipe path for s16le stereo PCM (set by StreamService before launch).</summary>
    public string? CaptureAudioPipePath { get; set; }

    public double CaptureFrameRate { get; set; } = 30.0;

    /// <summary>
    /// When true (default), <c>rtmps://</c> destinations get FFmpeg TLS verify flags.
    /// Matches the 1.2 operator proof; product gap closed in 1.5.
    /// </summary>
    public bool TlsVerify { get; set; } = true;

    /// <summary>Optional CA bundle for <c>-ca_file</c> when verifying RTMPS.</summary>
    public string? TlsCaFilePath { get; set; }

    /// <summary>Platform-first destination label (Twitch, Record to this PC, Custom SRT, …).</summary>
    public string Destination { get; set; } = OutputDestination.LocalTest;

    /// <summary>When true, also write a local MP4 (Save a copy) or record-only destination.</summary>
    public bool RecordLocally { get; set; }

    /// <summary>Destination path for local recording (required when <see cref="RecordLocally"/>).</summary>
    public string? LocalRecordingPath { get; set; }

    /// <summary>Milestone 5.2 second destination ("Also send to"), or <see cref="DualOutput.Off"/>.</summary>
    public string AlsoSendTo { get; set; } = DualOutput.Off;

    /// <summary>Server URL for the also-send-to destination (not persisted with the stream key).</summary>
    public string AlsoServerUrl { get; set; } = string.Empty;

    /// <summary>Also-send-to stream key. Never written to <c>pulsecast.json</c>.</summary>
    public string AlsoStreamKey { get; set; } = string.Empty;

    /// <summary>Which canvas this config publishes (primary=landscape, also=vertical).</summary>
    public OutputCanvas PublishCanvas { get; set; } = OutputCanvas.Landscape;

    /// <summary>Milestone 5.3 replay buffer — off until enabled.</summary>
    public bool ReplayBufferEnabled { get; set; }

    public int ReplayBufferSeconds { get; set; } = ReplayBuffer.DefaultSeconds;

    /// <summary>Milestone 5.3 virtual camera output — off until enabled.</summary>
    public bool VirtualCameraEnabled { get; set; }

    /// <summary>Milestone 5.3 optional studio mode — not the default window.</summary>
    public bool StudioModeEnabled { get; set; }

    public StudioTransition StudioTransition { get; set; } = StudioTransition.Cut;

    public string HotkeyGoLive { get; set; } = "F9";
    public string HotkeyStop { get; set; } = "F10";
    public string HotkeyMute { get; set; } = "F8";
    public string HotkeyLayoutSwitch { get; set; } = "F7";
    public string HotkeySaveReplay { get; set; } = "F11";
    public string HotkeyTake { get; set; } = "F6";

    /// <summary>Refuse to start without an SRT passphrase in <see cref="ServerUrl"/>.</summary>
    public bool SrtEncryptionRequired { get; set; }

    /// <summary>Refuse to start without an SRT passphrase in <see cref="AlsoServerUrl"/>.</summary>
    public bool AlsoSrtEncryptionRequired { get; set; }

    /// <summary>Sound choices carried only so they are saved with the other settings.</summary>
    public SoundPreferences? Sound { get; set; }

    public bool HasAlsoSendTo => DualOutput.IsEnabled(AlsoSendTo);

    /// <summary>Plain platform label for Basic settings (Twitch, YouTube, Custom, …).</summary>
    public string Platform { get; set; } = StreamingPlatform.LocalTest;

    public bool IsRecordOnly => OutputDestination.IsRecordOnly(Destination);

    public OutputProtocol Protocol => OutputDestination.ResolveProtocol(Destination);

    public StreamPreferences ToPreferences() => new()
    {
        Sound = Sound,
        ServerUrl = ServerUrl,
        Encoder = Encoder,
        BitrateKbps = BitrateKbps,
        Destination = Destination,
        Platform = OutputDestination.ToPlatform(Destination),
        RecordLocally = RecordLocally,
        LocalRecordingPath = LocalRecordingPath,
        AlsoSendTo = string.IsNullOrWhiteSpace(AlsoSendTo) ? DualOutput.Off : AlsoSendTo.Trim(),
        AlsoServerUrl = AlsoServerUrl,
        TlsVerify = TlsVerify,
        TlsCaFilePath = TlsCaFilePath,
        SrtEncryptionRequired = SrtEncryptionRequired,
        AlsoSrtEncryptionRequired = AlsoSrtEncryptionRequired,
        ReplayBufferEnabled = ReplayBufferEnabled,
        ReplayBufferSeconds = ReplayBuffer.ClampSeconds(ReplayBufferSeconds),
        VirtualCameraEnabled = VirtualCameraEnabled,
        StudioModeEnabled = StudioModeEnabled,
        StudioTransition = StudioMode.DisplayName(StudioTransition),
        HotkeyGoLive = string.IsNullOrWhiteSpace(HotkeyGoLive) ? "F9" : HotkeyGoLive.Trim(),
        HotkeyStop = string.IsNullOrWhiteSpace(HotkeyStop) ? "F10" : HotkeyStop.Trim(),
        HotkeyMute = string.IsNullOrWhiteSpace(HotkeyMute) ? "F8" : HotkeyMute.Trim(),
        HotkeyLayoutSwitch = string.IsNullOrWhiteSpace(HotkeyLayoutSwitch) ? "F7" : HotkeyLayoutSwitch.Trim(),
        HotkeySaveReplay = string.IsNullOrWhiteSpace(HotkeySaveReplay) ? "F11" : HotkeySaveReplay.Trim(),
        HotkeyTake = string.IsNullOrWhiteSpace(HotkeyTake) ? "F6" : HotkeyTake.Trim()
    };

    public static StreamConfig FromPreferences(StreamPreferences preferences) => new()
    {
        Sound = preferences.Sound,
        ServerUrl = preferences.ServerUrl,
        Encoder = preferences.Encoder,
        BitrateKbps = preferences.BitrateKbps,
        Destination = string.IsNullOrWhiteSpace(preferences.Destination)
            ? OutputDestination.FromPlatform(preferences.Platform, preferences.ServerUrl)
            : OutputDestination.NormalizeSaved(preferences.Destination),
        Platform = string.IsNullOrWhiteSpace(preferences.Platform)
            ? StreamingPlatform.InferFromServerUrl(preferences.ServerUrl)
            : StreamingPlatform.NormalizeSaved(preferences.Platform),
        RecordLocally = preferences.RecordLocally,
        LocalRecordingPath = preferences.LocalRecordingPath,
        AlsoSendTo = string.IsNullOrWhiteSpace(preferences.AlsoSendTo)
            ? DualOutput.Off
            : OutputDestination.NormalizeSaved(preferences.AlsoSendTo.Trim()),
        AlsoServerUrl = preferences.AlsoServerUrl ?? string.Empty,
        TlsVerify = preferences.TlsVerify,
        TlsCaFilePath = preferences.TlsCaFilePath,
        SrtEncryptionRequired = preferences.SrtEncryptionRequired,
        AlsoSrtEncryptionRequired = preferences.AlsoSrtEncryptionRequired,
        StreamKey = string.Empty,
        AlsoStreamKey = string.Empty,
        ReplayBufferEnabled = preferences.ReplayBufferEnabled,
        ReplayBufferSeconds = ReplayBuffer.ClampSeconds(
            preferences.ReplayBufferSeconds <= 0 ? ReplayBuffer.DefaultSeconds : preferences.ReplayBufferSeconds),
        VirtualCameraEnabled = preferences.VirtualCameraEnabled,
        StudioModeEnabled = preferences.StudioModeEnabled,
        StudioTransition = StudioMode.ParseTransition(preferences.StudioTransition),
        HotkeyGoLive = string.IsNullOrWhiteSpace(preferences.HotkeyGoLive) ? "F9" : preferences.HotkeyGoLive.Trim(),
        HotkeyStop = string.IsNullOrWhiteSpace(preferences.HotkeyStop) ? "F10" : preferences.HotkeyStop.Trim(),
        HotkeyMute = string.IsNullOrWhiteSpace(preferences.HotkeyMute) ? "F8" : preferences.HotkeyMute.Trim(),
        HotkeyLayoutSwitch = string.IsNullOrWhiteSpace(preferences.HotkeyLayoutSwitch)
            ? "F7"
            : preferences.HotkeyLayoutSwitch.Trim(),
        HotkeySaveReplay = string.IsNullOrWhiteSpace(preferences.HotkeySaveReplay)
            ? "F11"
            : preferences.HotkeySaveReplay.Trim(),
        HotkeyTake = string.IsNullOrWhiteSpace(preferences.HotkeyTake) ? "F6" : preferences.HotkeyTake.Trim()
    };
}
