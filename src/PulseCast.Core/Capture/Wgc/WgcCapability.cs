using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace PulseCast.App.Capture.Wgc;

/// <summary>Windows Graphics Capture OS/API support probe.</summary>
[SupportedOSPlatform("windows10.0.19041")]
public static class WgcCapability
{
    public static bool IsSupported()
    {
        try
        {
            if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 18362))
            {
                return false;
            }

            // Prefer WinRT projected API when the Windows TFM projections are present.
            return Windows.Graphics.Capture.GraphicsCaptureSession.IsSupported();
        }
        catch (Exception ex) when (ex is TypeLoadException or COMException or MissingMethodException)
        {
            return false;
        }
    }

    public static string Describe()
    {
        if (!OperatingSystem.IsWindows())
        {
            return "WGC unsupported: not Windows.";
        }

        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 18362))
        {
            return "WGC unsupported: requires Windows 10 1903 (build 18362) or later.";
        }

        return IsSupported()
            ? "WGC supported (GraphicsCaptureSession.IsSupported=true)."
            : "WGC unsupported on this session (IsSupported=false — Session 0 / policy / build).";
    }
}
