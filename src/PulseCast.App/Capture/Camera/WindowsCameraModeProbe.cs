using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace PulseCast.App.Capture.Camera;

/// <summary>Reads only the video modes reported by the selected Media Foundation device.</summary>
[SupportedOSPlatform("windows10.0.19041")]
internal static class WindowsCameraModeProbe
{
    public static IReadOnlyList<CameraCaptureMode> TryProbe(string symbolicLink)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(symbolicLink))
        {
            return Array.Empty<CameraCaptureMode>();
        }

        IMFMediaSource? source = null;
        IMFSourceReader? reader = null;
        try
        {
            source = MediaFoundationDevice.OpenMediaSource(symbolicLink);
            reader = MediaFoundationDevice.CreateReader(source, callback: null);
            return MediaFoundationDevice.ReadModes(reader);
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or ArgumentException
                                       or TypeLoadException or DllNotFoundException or EntryPointNotFoundException)
        {
            return Array.Empty<CameraCaptureMode>();
        }
        finally
        {
            MediaFoundationInterop.Release(ref reader);
            MediaFoundationDevice.Shutdown(ref source);
        }
    }
}
