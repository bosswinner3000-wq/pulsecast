namespace PulseCast.App.Capture.Camera;

/// <summary>Attaches a discovered device + reported mode to a preview layer (plain name).</summary>
public static class CameraLayerBinder
{
    public static void Bind(PreviewLayer layer, CameraDeviceInfo device, CameraCaptureMode mode)
    {
        ArgumentNullException.ThrowIfNull(layer);
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(mode);

        layer.DisplayName = device.PlainName;
        layer.BoundDeviceId = device.Id;
        layer.BoundModeLabel = mode.DisplayLabel;
        layer.BoundVendorHonesty = device.IsUvcClassCompliant
            ? string.Empty
            : (string.IsNullOrWhiteSpace(device.VendorHonestyNote)
                ? CameraDeviceInfo.VendorNonUvcHonesty
                : device.VendorHonestyNote);
    }

    public static bool TryBindFromHub(PreviewLayer layer, CameraDeviceHub hub, CameraDeviceKind kind)
    {
        ArgumentNullException.ThrowIfNull(layer);
        ArgumentNullException.ThrowIfNull(hub);

        var device = hub.OfKind(kind).FirstOrDefault();
        if (device is null)
        {
            layer.BoundDeviceId = null;
            layer.BoundModeLabel = null;
            layer.BoundVendorHonesty = string.Empty;
            return false;
        }

        if (device.Modes.Count == 0)
        {
            // Device is listed by plain name; modes stay empty until the device reports them.
            layer.DisplayName = device.PlainName;
            layer.BoundDeviceId = device.Id;
            layer.BoundModeLabel = null;
            layer.BoundVendorHonesty = device.IsUvcClassCompliant
                ? string.Empty
                : (string.IsNullOrWhiteSpace(device.VendorHonestyNote)
                    ? CameraDeviceInfo.VendorNonUvcHonesty
                    : device.VendorHonestyNote);
            return true;
        }

        Bind(layer, device, CameraCaptureMode.AutoPick(device.Modes));
        return true;
    }

    public static CameraDeviceKind? KindForLayer(PreviewLayerKind kind) =>
        kind switch
        {
            PreviewLayerKind.CameraStub => CameraDeviceKind.Webcam,
            PreviewLayerKind.PhoneStub => CameraDeviceKind.Phone,
            PreviewLayerKind.CaptureCardStub => CameraDeviceKind.CaptureCard,
            PreviewLayerKind.VirtualCameraStub => CameraDeviceKind.VirtualCamera,
            _ => null
        };
}
