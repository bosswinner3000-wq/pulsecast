using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace PulseCast.App.Capture.Camera;

/// <summary>
/// Optional Media Foundation mode probe. Returns only modes the device reports;
/// on failure returns an empty list (never invents resolutions or frame rates).
/// </summary>
[SupportedOSPlatform("windows10.0.19041")]
internal static class WindowsCameraModeProbe
{
    /// <summary>
    /// Placeholder probe attached to an MF activate/attributes object.
    /// Full IMFMediaType walking is deferred when activation is unsafe in CI;
    /// callers must treat an empty list as "unknown until open", not as zero capability.
    /// </summary>
    public static IReadOnlyList<CameraCaptureMode> TryProbe(WindowsCameraDeviceEnumerator.IMFAttributes _)
    {
        // Honest empty: do not invent 4K · 120 fps. Simulated enumerator supplies
        // deterministic modes for unit tests; live Windows mode lists land when
        // capture-open wiring (Media Foundation / Windows.Media.Capture) is soaked on hardware.
        return Array.Empty<CameraCaptureMode>();
    }
}
