using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace PulseCast.App.Capture.Camera;

/// <summary>Reads only the video modes reported by the selected Media Foundation device.</summary>
[SupportedOSPlatform("windows10.0.19041")]
internal static class WindowsCameraModeProbe
{
    public static CameraModeProbeResult TryProbe(string symbolicLink)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(symbolicLink))
        {
            return CameraModeProbeResult.Empty;
        }

        IMFMediaSource? source = null;
        IMFSourceReader? reader = null;
        try
        {
            source = MediaFoundationDevice.OpenMediaSource(symbolicLink);
            reader = MediaFoundationDevice.CreateReader(source, callback: null);
            return new CameraModeProbeResult(MediaFoundationDevice.ReadModes(reader), FailureHResult: null);
        }
        catch (COMException ex)
        {
            return new CameraModeProbeResult(Array.Empty<CameraCaptureMode>(), ex.HResult);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException
                                       or InvalidCastException or TypeLoadException or DllNotFoundException or EntryPointNotFoundException)
        {
            return CameraModeProbeResult.Empty;
        }
        finally
        {
            MediaFoundationInterop.Release(ref reader);
            MediaFoundationDevice.Shutdown(ref source);
        }
    }
}

internal readonly record struct CameraModeProbeResult(
    IReadOnlyList<CameraCaptureMode> Modes,
    int? FailureHResult)
{
    public static CameraModeProbeResult Empty { get; } = new(Array.Empty<CameraCaptureMode>(), null);
}
