using PulseCast.App.Capture;
using PulseCast.App.Services;

namespace PulseCast.App.Models;

/// <summary>
/// Full in-memory session configuration. <see cref="StreamKey"/> is never persisted.
/// </summary>
public sealed class StreamConfig
{
    public string ServerUrl { get; set; } = "rtmp://localhost/live";
    public string StreamKey { get; set; } = string.Empty;
    /// <summary>User request: Auto, NVENC, QSV, AMF, or x264.</summary>
    public string Encoder { get; set; } = "x264";

    /// <summary>
    /// Resolved FFmpeg encoder id after capability selection (e.g. h264_nvenc / libx264).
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

    /// <summary>Ephemeral also-send-to stream key — never persisted.</summary>
    public string AlsoStreamKey { get; set; } = string.Empty;

    /// <summary>Which canvas this config publishes (primary=landscape, also=vertical).</summary>
    public OutputCanvas PublishCanvas { get; set; } = OutputCanvas.Landscape;

    public bool HasAlsoSendTo => DualOutput.IsEnabled(AlsoSendTo);

    public bool IsRecordOnly => OutputDestination.IsRecordOnly(Destination);

    public OutputProtocol Protocol => OutputDestination.ResolveProtocol(Destination);

    public StreamPreferences ToPreferences() => new()
    {
        ServerUrl = ServerUrl,
        Encoder = Encoder,
        BitrateKbps = BitrateKbps,
        Destination = Destination,
        RecordLocally = RecordLocally,
        LocalRecordingPath = LocalRecordingPath,
        AlsoSendTo = string.IsNullOrWhiteSpace(AlsoSendTo) ? DualOutput.Off : AlsoSendTo.Trim(),
        AlsoServerUrl = AlsoServerUrl
    };

    public static StreamConfig FromPreferences(StreamPreferences preferences) => new()
    {
        ServerUrl = preferences.ServerUrl,
        Encoder = preferences.Encoder,
        BitrateKbps = preferences.BitrateKbps,
        Destination = string.IsNullOrWhiteSpace(preferences.Destination)
            ? OutputDestination.InferFromServerUrl(preferences.ServerUrl)
            : preferences.Destination,
        RecordLocally = preferences.RecordLocally,
        LocalRecordingPath = preferences.LocalRecordingPath,
        AlsoSendTo = string.IsNullOrWhiteSpace(preferences.AlsoSendTo)
            ? DualOutput.Off
            : preferences.AlsoSendTo.Trim(),
        AlsoServerUrl = preferences.AlsoServerUrl ?? string.Empty,
        StreamKey = string.Empty,
        AlsoStreamKey = string.Empty
    };
}
