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
    /// <summary>User request: Auto, NVENC, QSV, AMF, or x264. Fresh sessions default to Auto.</summary>
    public string Encoder { get; set; } = "Auto";

    /// <summary>
    /// Optional pre-resolved FFmpeg codec id (e.g. libx264). When set, Start skips the encoder probe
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

    /// <summary>Ephemeral also-send-to stream key — never persisted.</summary>
    public string AlsoStreamKey { get; set; } = string.Empty;

    /// <summary>Which canvas this config publishes (primary=landscape, also=vertical).</summary>
    public OutputCanvas PublishCanvas { get; set; } = OutputCanvas.Landscape;

    public bool HasAlsoSendTo => DualOutput.IsEnabled(AlsoSendTo);

    /// <summary>Plain platform label for Basic settings (Twitch, YouTube, Custom, …).</summary>
    public string Platform { get; set; } = StreamingPlatform.LocalTest;

    public bool IsRecordOnly => OutputDestination.IsRecordOnly(Destination);

    public OutputProtocol Protocol => OutputDestination.ResolveProtocol(Destination);

    public StreamPreferences ToPreferences() => new()
    {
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
        TlsCaFilePath = TlsCaFilePath
    };

    public static StreamConfig FromPreferences(StreamPreferences preferences) => new()
    {
        ServerUrl = preferences.ServerUrl,
        Encoder = preferences.Encoder,
        BitrateKbps = preferences.BitrateKbps,
        Destination = string.IsNullOrWhiteSpace(preferences.Destination)
            ? OutputDestination.FromPlatform(preferences.Platform, preferences.ServerUrl)
            : preferences.Destination,
        Platform = string.IsNullOrWhiteSpace(preferences.Platform)
            ? StreamingPlatform.InferFromServerUrl(preferences.ServerUrl)
            : preferences.Platform,
        RecordLocally = preferences.RecordLocally,
        LocalRecordingPath = preferences.LocalRecordingPath,
        AlsoSendTo = string.IsNullOrWhiteSpace(preferences.AlsoSendTo)
            ? DualOutput.Off
            : preferences.AlsoSendTo.Trim(),
        AlsoServerUrl = preferences.AlsoServerUrl ?? string.Empty,
        TlsVerify = preferences.TlsVerify,
        TlsCaFilePath = preferences.TlsCaFilePath,
        StreamKey = string.Empty,
        AlsoStreamKey = string.Empty
    };
}
