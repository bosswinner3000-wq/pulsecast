using PulseCast.App.Capture.Camera;

namespace PulseCast.App.Capture;

/// <summary>
/// Applies a named layout to the preview layer graph. No scene collections —
/// just Screen / Screen and camera / Camera. Cameras bind from the device hub (3.2).
/// </summary>
public sealed class LayoutSession
{
    private readonly PreviewLayerGraph _graph;
    private readonly CameraDeviceHub? _cameras;

    public LayoutSession(PreviewLayerGraph graph, CameraDeviceHub? cameras = null)
    {
        _graph = graph ?? throw new ArgumentNullException(nameof(graph));
        _cameras = cameras;
        Current = NamedLayoutKind.Screen;
        HonestyNote = ScreenHonesty;
        StatusLine = "Layout: Screen";
        if (_cameras is not null)
        {
            _cameras.Changed += OnCamerasChanged;
        }
    }

    public const string ScreenHonesty =
        "Layout: Screen — the big preview is your screen. No collection manager.";

    public const string ScreenAndCameraWaitingHonesty =
        "Layout: Screen and camera — plug in a UVC webcam and it appears by plain name.";

    public const string CameraWaitingHonesty =
        "Layout: Camera — plug in a UVC webcam; only the modes it reports are listed.";

    public NamedLayoutKind Current { get; private set; }

    public string CurrentDisplayName => NamedLayoutCatalog.Get(Current).DisplayName;

    /// <summary>Optional webcam id from Basic settings; otherwise the first listed webcam.</summary>
    public string? PreferredWebcamId { get; set; }

    public string HonestyNote { get; private set; }

    public string StatusLine { get; private set; }

    public event Action? Changed;

    public void DetachCameras()
    {
        if (_cameras is not null)
        {
            _cameras.Changed -= OnCamerasChanged;
        }
    }

    public void Apply(NamedLayoutKind kind)
    {
        Current = kind;
        switch (kind)
        {
            case NamedLayoutKind.Screen:
                HideDeviceLayers();
                HonestyNote = ScreenHonesty;
                StatusLine = "Layout: Screen";
                break;
            case NamedLayoutKind.ScreenAndCamera:
                EnsureCamera(pip: true);
                break;
            case NamedLayoutKind.Camera:
                EnsureCamera(pip: false);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(kind), kind, null);
        }

        Changed?.Invoke();
    }

    private void OnCamerasChanged()
    {
        if (Current is NamedLayoutKind.ScreenAndCamera or NamedLayoutKind.Camera)
        {
            Apply(Current);
        }
    }

    private void HideDeviceLayers()
    {
        foreach (var layer in _graph.Layers)
        {
            if (IsDeviceLayer(layer.Kind))
            {
                _graph.SetVisible(layer.Id, false);
            }
        }
    }

    private void EnsureCamera(bool pip)
    {
        var camera = _graph.Layers.FirstOrDefault(l => l.Kind == PreviewLayerKind.CameraStub);
        if (camera is null)
        {
            camera = _graph.AddFromCatalog(PreviewLayerKind.CameraStub);
        }

        if (pip)
        {
            camera.X = 0.68f;
            camera.Y = 0.62f;
            camera.Width = 0.28f;
            camera.Height = 0.32f;
        }
        else
        {
            camera.X = 0f;
            camera.Y = 0f;
            camera.Width = 1f;
            camera.Height = 1f;
        }

        camera.ClampGeometry();

        var bound = false;
        if (_cameras is not null)
        {
            var preferred = !string.IsNullOrWhiteSpace(PreferredWebcamId)
                ? _cameras.FindById(PreferredWebcamId!)
                : null;
            if (preferred is not null && preferred.Kind == CameraDeviceKind.Webcam)
            {
                if (preferred.Modes.Count > 0)
                {
                    CameraLayerBinder.Bind(camera, preferred, CameraCaptureMode.AutoPick(preferred.Modes));
                }
                else
                {
                    CameraLayerBinder.TryBindFromHub(camera, _cameras, CameraDeviceKind.Webcam);
                    camera.DisplayName = preferred.PlainName;
                    camera.BoundDeviceId = preferred.Id;
                }

                bound = camera.IsBoundToDevice;
            }
            else
            {
                bound = CameraLayerBinder.TryBindFromHub(camera, _cameras, CameraDeviceKind.Webcam);
            }
        }

        if (bound)
        {
            var mode = string.IsNullOrWhiteSpace(camera.BoundModeLabel)
                ? "reported modes when available"
                : camera.BoundModeLabel;
            HonestyNote = pip
                ? $"Layout: Screen and camera — {camera.DisplayName} ({mode})."
                : $"Layout: Camera — {camera.DisplayName} ({mode}).";
            StatusLine = pip ? "Layout: Screen and camera" : "Layout: Camera";
        }
        else
        {
            camera.DisplayName = "Your camera";
            camera.BoundDeviceId = null;
            camera.BoundModeLabel = null;
            camera.BoundVendorHonesty = string.Empty;
            HonestyNote = pip ? ScreenAndCameraWaitingHonesty : CameraWaitingHonesty;
            StatusLine = pip ? "Layout: Screen and camera" : "Layout: Camera";
        }

        _graph.SetVisible(camera.Id, true);
        _graph.Select(camera.Id);
        _graph.NotifyMutated();
    }

    private static bool IsDeviceLayer(PreviewLayerKind kind) =>
        kind is PreviewLayerKind.CameraStub
            or PreviewLayerKind.PhoneStub
            or PreviewLayerKind.CaptureCardStub
            or PreviewLayerKind.VirtualCameraStub;
}
