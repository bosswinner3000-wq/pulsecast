using PulseCast.App.Capture;

namespace PulseCast.App.Capture.Camera;

/// <summary>Attaches a discovered device + reported mode to a preview layer (plain name).</summary>
public static class CameraLayerBinder
{
    public static void Bind(PreviewLayer layer, CameraDeviceInfo device, CameraCaptureMode mode)
    {
        ArgumentNullException.ThrowIfNull(layer);
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(mode);

        BindListedDevice(layer, device, mode);
    }

    /// <summary>
    /// Bind a listed device even when it has not reported modes yet.
    /// The chosen device id is preserved; empty modes do not fall back to another device.
    /// </summary>
    public static void BindListedDevice(
        PreviewLayer layer,
        CameraDeviceInfo device,
        CameraCaptureMode? mode = null)
    {
        ArgumentNullException.ThrowIfNull(layer);
        ArgumentNullException.ThrowIfNull(device);

        var resolved = mode
            ?? (device.Modes.Count > 0 ? CameraCaptureMode.AutoPick(device.Modes) : null);
        layer.DisplayName = device.PlainName;
        layer.BoundDeviceId = device.Id;
        layer.BoundModeLabel = resolved?.DisplayLabel;
        layer.BoundModeKey = resolved?.IdentityKey;
        layer.BoundVendorHonesty = device.IsUvcClassCompliant
            ? string.Empty
            : (string.IsNullOrWhiteSpace(device.VendorHonestyNote)
                ? CameraDeviceInfo.VendorNonUvcHonesty
                : device.VendorHonestyNote);
        layer.NoteBindingChanged();
    }

    public static void Unbind(PreviewLayer layer)
    {
        ArgumentNullException.ThrowIfNull(layer);
        layer.DisplayName = DefaultDisplayName(layer.Kind);
        layer.BoundDeviceId = null;
        layer.BoundModeLabel = null;
        layer.BoundModeKey = null;
        layer.BoundVendorHonesty = string.Empty;
        layer.NoteBindingChanged();
        layer.ClearSource();
    }

    public static void ApplyPickerSelection(
        PreviewLayerGraph graph,
        CameraDeviceInfo? device,
        CameraCaptureMode? mode = null)
    {
        ArgumentNullException.ThrowIfNull(graph);

        foreach (var layer in graph.Layers)
        {
            if (KindForLayer(layer.Kind) is not { } kind)
            {
                continue;
            }

            if (device is null)
            {
                Unbind(layer);
                continue;
            }

            if (device.Kind != kind)
            {
                continue;
            }

            BindListedDevice(layer, device, mode);
        }

        graph.NotifyMutated();
    }

    public static bool TryBindFromHub(PreviewLayer layer, CameraDeviceHub hub, CameraDeviceKind kind)
    {
        ArgumentNullException.ThrowIfNull(layer);
        ArgumentNullException.ThrowIfNull(hub);

        var device = hub.OfKind(kind).FirstOrDefault();
        if (device is null)
        {
            Unbind(layer);
            return false;
        }

        BindListedDevice(
            layer,
            device,
            device.Modes.Count == 0 ? null : CameraCaptureMode.AutoPick(device.Modes));
        return true;
    }

    public static string DefaultDisplayName(PreviewLayerKind kind) =>
        kind switch
        {
            PreviewLayerKind.CameraStub => "Your camera",
            PreviewLayerKind.PhoneStub => "Your phone",
            PreviewLayerKind.CaptureCardStub => "Capture card",
            PreviewLayerKind.VirtualCameraStub => "Virtual camera",
            _ => "Layer"
        };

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
