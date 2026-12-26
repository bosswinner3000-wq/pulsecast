namespace PulseCast.App.Capture.Camera;

/// <summary>
/// Deterministic device list for unit tests and non-Windows honesty.
/// Does not invent modes beyond what is seeded.
/// </summary>
public sealed class SimulatedCameraDeviceEnumerator : ICameraDeviceEnumerator
{
    private readonly List<CameraDeviceInfo> _devices = new();
    private readonly object _gate = new();

    public string BackendDescription => "Simulated camera enumerator (deterministic UVC demo / test list).";

    public void Add(CameraDeviceInfo device)
    {
        ArgumentNullException.ThrowIfNull(device);
        lock (_gate)
        {
            _devices.RemoveAll(d => d.Id == device.Id);
            _devices.Add(device);
        }
    }

    public bool Remove(string id)
    {
        lock (_gate)
        {
            return _devices.RemoveAll(d => d.Id == id) > 0;
        }
    }

    public IReadOnlyList<CameraDeviceInfo> Enumerate()
    {
        lock (_gate)
        {
            return _devices.ToArray();
        }
    }

    /// <summary>
    /// Demo UVC webcam + phone USB webcam + UVC capture card + virtual cam + vendor non-UVC card.
    /// </summary>
    public static SimulatedCameraDeviceEnumerator CreateDemo()
    {
        var enumerator = new SimulatedCameraDeviceEnumerator();
        enumerator.Add(
            new CameraDeviceInfo(
                "sim-uvc-webcam",
                "Logitech C920",
                CameraDeviceKind.Webcam,
                IsUvcClassCompliant: true,
                Modes: new[]
                {
                    new CameraCaptureMode(1920, 1080, 30, "MJPG"),
                    new CameraCaptureMode(1280, 720, 30, "MJPG"),
                    new CameraCaptureMode(640, 480, 30, "YUY2")
                },
                VendorHonestyNote: string.Empty));

        enumerator.Add(
            new CameraDeviceInfo(
                "sim-phone-pixel-uvc",
                "Pixel 8 Android Webcam",
                CameraDeviceKind.Phone,
                IsUvcClassCompliant: true,
                Modes: new[]
                {
                    new CameraCaptureMode(1920, 1080, 30, "MJPG"),
                    new CameraCaptureMode(1280, 720, 30, "MJPG")
                },
                VendorHonestyNote: string.Empty));

        enumerator.Add(
            new CameraDeviceInfo(
                "sim-uvc-camlink",
                "Elgato Cam Link 4K",
                CameraDeviceKind.CaptureCard,
                IsUvcClassCompliant: true,
                Modes: new[]
                {
                    new CameraCaptureMode(3840, 2160, 30, "NV12"),
                    new CameraCaptureMode(1920, 1080, 60, "NV12"),
                    new CameraCaptureMode(1920, 1080, 30, "YUY2")
                },
                VendorHonestyNote: string.Empty));

        enumerator.Add(
            new CameraDeviceInfo(
                "sim-virtual-obs",
                "OBS Virtual Camera",
                CameraDeviceKind.VirtualCamera,
                IsUvcClassCompliant: true,
                Modes: new[]
                {
                    new CameraCaptureMode(1920, 1080, 30, "NV12"),
                    new CameraCaptureMode(1280, 720, 30, "NV12")
                },
                VendorHonestyNote: string.Empty));

        enumerator.Add(
            new CameraDeviceInfo(
                "sim-vendor-decklink",
                "Blackmagic Design DeckLink Mini Recorder",
                CameraDeviceKind.CaptureCard,
                IsUvcClassCompliant: false,
                Modes: new[]
                {
                    new CameraCaptureMode(1920, 1080, 60, "UYVY")
                },
                VendorHonestyNote: CameraDeviceInfo.VendorNonUvcHonesty));

        return enumerator;
    }
}
