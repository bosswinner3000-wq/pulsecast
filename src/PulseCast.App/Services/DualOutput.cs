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
    /// Live dual-destination receiver proof stays with PulseCast Dev soaks — not claimed green here.
    /// </summary>
    public const string ReceiverProofHonesty =
        "Dual output (landscape + vertical) is wired in the publisher path; live receiver proof for both destinations is PulseCast Dev soak evidence — not claimed green here.";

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
    /// Save a copy stays on the primary (landscape) lane.
    /// </summary>
    public static StreamConfig BuildAlsoLaneConfig(StreamConfig primary, VerticalCanvas vertical)
    {
        ArgumentNullException.ThrowIfNull(primary);
        ArgumentNullException.ThrowIfNull(vertical);

        return new StreamConfig
        {
            ServerUrl = primary.AlsoServerUrl,
            StreamKey = primary.AlsoStreamKey,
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
            RecordLocally = false,
            LocalRecordingPath = null,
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
