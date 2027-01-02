namespace PulseCast.App.Capture.Camera;

/// <summary>A video capture device listed by plain name with only the modes it reports.</summary>
public sealed record CameraDeviceInfo(
    string Id,
    string PlainName,
    CameraDeviceKind Kind,
    bool IsUvcClassCompliant,
    IReadOnlyList<CameraCaptureMode> Modes,
    string VendorHonestyNote,
    int? ModeProbeHResult = null,
    bool IsMediaFoundationSymbolicLink = true)
{
    public const string VendorNonUvcHonesty =
        "Vendor-proprietary (non-UVC) cards may still need the vendor's own driver. "
        + "PulseCast uses the device once Windows lists it; it does not replace that driver.";
}
