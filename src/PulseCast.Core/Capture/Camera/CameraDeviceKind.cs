namespace PulseCast.App.Capture.Camera;

/// <summary>Plain device roles — webcam, UVC capture card, virtual cam, phone (3.3).</summary>
public enum CameraDeviceKind
{
    Webcam,
    CaptureCard,
    VirtualCamera,
    /// <summary>USB webcam mode or Windows connected / Phone Link camera.</summary>
    Phone
}
