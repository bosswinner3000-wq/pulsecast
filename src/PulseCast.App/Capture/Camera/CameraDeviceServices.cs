namespace PulseCast.App.Capture.Camera;

/// <summary>Default camera hub wiring for the app (Windows MF path, sim for tests).</summary>
public static class CameraDeviceServices
{
    public static CameraDeviceHub CreateDefaultHub()
    {
        if (OperatingSystem.IsWindows())
        {
            return new CameraDeviceHub(
                new WindowsCameraDeviceEnumerator(),
                new WindowsCameraHotPlugWatcher());
        }

        // WinForms app is Windows-targeted; this branch is compile/honesty for non-Windows hosts.
        return new CameraDeviceHub(
            new SimulatedCameraDeviceEnumerator(),
            new SimulatedCameraHotPlugWatcher());
    }

    public static CameraDeviceHub CreateSimulatedDemoHub() =>
        new(SimulatedCameraDeviceEnumerator.CreateDemo(), new SimulatedCameraHotPlugWatcher());

    public static ICameraCaptureSourceFactory CreateDefaultCaptureFactory()
    {
        if (OperatingSystem.IsWindows())
        {
            return new WindowsCameraCaptureSourceFactory();
        }

        return new SimulatedCameraCaptureSourceFactory();
    }
}
