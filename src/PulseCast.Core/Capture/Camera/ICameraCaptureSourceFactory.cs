namespace PulseCast.App.Capture.Camera;

/// <summary>
/// Opens a video capture source for a listed camera/card. Media Foundation /
/// Windows.Media.Capture implementations run on Windows; sim covers compile honesty.
/// </summary>
public interface ICameraCaptureSourceFactory
{
    /// <summary>Backend honesty label (MF, Windows.Media.Capture, or sim).</summary>
    string BackendDescription { get; }

    /// <summary>
    /// Try to open <paramref name="device"/> at <paramref name="mode"/>.
    /// Returns null when the path is unavailable (not Windows / no driver) — never invents frames as live.
    /// </summary>
    IVideoCaptureSource? TryOpen(CameraDeviceInfo device, CameraCaptureMode mode);
}
