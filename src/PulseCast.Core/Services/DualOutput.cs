using PulseCast.App.Capture;
using PulseCast.App.Models;

namespace PulseCast.App.Services;

/// <summary>
/// Milestone 5.2 dual output: a second destination is "Also send to" (not a protocol class).
/// Landscape canvas → primary; vertical canvas (2.3) → also-send-to.
/// </summary>
public static class DualOutput
{
    public const string Off = "Off";
    public const string AlsoSendToLabel = "Also send to";

    /// <summary>
    /// Publisher path is wired; live dual-destination receiver testing is still pending.
    /// </summary>
    public const string ReceiverProofHonesty =
        "Dual output (landscape + vertical) is wired in the publisher path. Live dual-destination receiver testing is still pending.";

    /// <summary>Off first, then the same platform/protocol catalog as the primary picker.</summary>
    public static readonly string[] AlsoSendToChoices =
        new[] { Off }.Concat(OutputDestination.All).ToArray();

    public static bool IsEnabled(string? alsoSendTo) =>
        !string.IsNullOrWhiteSpace(alsoSendTo)
        && !string.Equals(alsoSendTo.Trim(), Off, StringComparison.OrdinalIgnoreCase);

    public static OutputCanvas CanvasForLane(DestinationLaneId lane) =>
        lane == DestinationLaneId.Primary ? OutputCanvas.Landscape : OutputCanvas.Vertical;

    /// <summary>
    /// Builds the also-send-to lane config: vertical canvas size, separate destination/URL/key.
    /// Save a copy stays on the primary (landscape) lane. Record to this PC on this lane
    /// writes the vertical canvas to its own file. The encoder is the one chosen for the session.
    /// </summary>
    public static StreamConfig BuildAlsoLaneConfig(StreamConfig primary, VerticalCanvas vertical)
    {
        ArgumentNullException.ThrowIfNull(primary);
        ArgumentNullException.ThrowIfNull(vertical);

        var record = VerticalRecording.IsSelected(primary.AlsoSendTo);
        return new StreamConfig
        {
            ServerUrl = record ? string.Empty : primary.AlsoServerUrl,
            StreamKey = record ? string.Empty : primary.AlsoStreamKey,
            Encoder = primary.Encoder,
            ResolvedFfmpegEncoder = primary.ResolvedFfmpegEncoder,
            CompositionMode = primary.CompositionMode,
            BitrateKbps = primary.BitrateKbps,
            InputKind = primary.InputKind,
            CaptureSourceDisplayName = primary.CaptureSourceDisplayName,
            MicrophoneDeviceId = primary.MicrophoneDeviceId,
            LoopbackDeviceId = primary.LoopbackDeviceId,
            CaptureWidth = vertical.Width,
            CaptureHeight = vertical.Height,
            CaptureFrameRate = primary.CaptureFrameRate,
            CaptureVideoPipePath = primary.CaptureVideoPipePath,
            CaptureAudioPipePath = primary.CaptureAudioPipePath,
            Destination = string.IsNullOrWhiteSpace(primary.AlsoSendTo) ? Off : primary.AlsoSendTo.Trim(),
            Platform = OutputDestination.ToPlatform(
                string.IsNullOrWhiteSpace(primary.AlsoSendTo) ? Off : primary.AlsoSendTo.Trim()),
            RecordLocally = record,
            LocalRecordingPath = record
                ? VerticalRecording.NewFilePath(primary.LocalRecordingPath, DateTime.Now)
                : null,
            AlsoSendTo = Off,
            AlsoServerUrl = string.Empty,
            AlsoStreamKey = string.Empty,
            PublishCanvas = OutputCanvas.Vertical,
            TlsVerify = primary.TlsVerify,
            TlsCaFilePath = primary.TlsCaFilePath
        };
    }
}

public enum OutputCanvas
{
    Landscape,
    Vertical
}

public enum DestinationLaneId
{
    Primary,
    AlsoSendTo
}
