namespace PulseCast.App.Capture.Camera;

/// <summary>Default camera hub wiring for the app (Windows MF path, sim for tests).</summary>
public static class CameraDeviceServices
{
    public static CameraDeviceHub CreateDefaultHub()
    {
        if (OperatingSystem.IsWindows()
            && !Services.SafeMode.IsActive
            && !string.Equals(
                Environment.GetEnvironmentVariable("PULSECAST_CAMERA_BACKEND"),
                "sim",
                StringComparison.OrdinalIgnoreCase))
        {
            return new CameraDeviceHub(
                new WindowsCameraDeviceEnumerator(),
                new WindowsCameraHotPlugWatcher(),
                new CameraModeProbeCache(),
                backgroundListingRetryDelay: TimeSpan.FromSeconds(1));
        }

        // Non-Windows hosts, and Windows CI with PULSECAST_CAMERA_BACKEND=sim.
        return new CameraDeviceHub(
            new SimulatedCameraDeviceEnumerator(),
            new SimulatedCameraHotPlugWatcher());
    }

    public static CameraDeviceHub CreateSimulatedDemoHub() =>
        new(SimulatedCameraDeviceEnumerator.CreateDemo(), new SimulatedCameraHotPlugWatcher());

    public static ICameraCaptureSourceFactory CreateDefaultCaptureFactory()
    {
        if (OperatingSystem.IsWindows()
            && !Services.SafeMode.IsActive
            && !string.Equals(
                Environment.GetEnvironmentVariable("PULSECAST_CAMERA_BACKEND"),
                "sim",
                StringComparison.OrdinalIgnoreCase))
        {
            return new WindowsCameraCaptureSourceFactory();
        }

        return new SimulatedCameraCaptureSourceFactory();
    }
}
