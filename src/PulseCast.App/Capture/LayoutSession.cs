namespace PulseCast.App.Capture;

/// <summary>
/// Applies a named layout to the preview layer graph. No scene collections —
/// just Screen / Screen and camera / Camera.
/// </summary>
public sealed class LayoutSession
{
    private readonly PreviewLayerGraph _graph;
    private readonly object _gate = new();

    public LayoutSession(PreviewLayerGraph graph)
    {
        _graph = graph ?? throw new ArgumentNullException(nameof(graph));
        _current = NamedLayoutKind.Screen;
        _honestyNote = ScreenHonesty;
        _statusLine = "Layout: Screen";
    }

    public const string ScreenHonesty =
        "Layout: Screen — the big preview is your screen. No collection manager.";

    public const string ScreenAndCameraHonesty =
        "Layout: Screen and camera — camera is a placeholder until a live device is wired.";

    public const string CameraLayoutHonesty =
        "Layout: Camera — live camera is deferred; showing a full-frame placeholder.";

    public NamedLayoutKind Current
    {
        get
        {
            lock (_gate)
            {
                return _current;
            }
        }
    }

    public string CurrentDisplayName => NamedLayoutCatalog.Get(Current).DisplayName;

    public string HonestyNote
    {
        get
        {
            lock (_gate)
            {
                return _honestyNote;
            }
        }
    }

    public string StatusLine
    {
        get
        {
            lock (_gate)
            {
                return _statusLine;
            }
        }
    }

    public event Action? Changed;

    private NamedLayoutKind _current;
    private string _honestyNote = ScreenHonesty;
    private string _statusLine = "Layout: Screen";

    public void Apply(NamedLayoutKind kind)
    {
        if (kind is not NamedLayoutKind.Screen
            and not NamedLayoutKind.ScreenAndCamera
            and not NamedLayoutKind.Camera)
        {
            throw new ArgumentOutOfRangeException(nameof(kind), kind, null);
        }

        lock (_gate)
        {
            _current = kind;
            switch (kind)
            {
                case NamedLayoutKind.Screen:
                    HideDeviceStubs();
                    _honestyNote = ScreenHonesty;
                    _statusLine = "Layout: Screen";
                    break;
                case NamedLayoutKind.ScreenAndCamera:
                    EnsureCamera(pip: true);
                    _honestyNote = ScreenAndCameraHonesty;
                    _statusLine = "Layout: Screen and camera";
                    break;
                case NamedLayoutKind.Camera:
                    EnsureCamera(pip: false);
                    _honestyNote = CameraLayoutHonesty;
                    _statusLine = "Layout: Camera";
                    break;
            }
        }

        Changed?.Invoke();
    }

    private void HideDeviceStubs()
    {
        foreach (var layer in _graph.Layers)
        {
            if (IsDeviceStub(layer.Kind))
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
            _graph.SetGeometry(camera.Id, 0.68f, 0.62f, 0.28f, 0.32f);
        }
        else
        {
            _graph.SetGeometry(camera.Id, 0f, 0f, 1f, 1f);
        }

        _graph.SetVisible(camera.Id, true);
        _graph.Select(camera.Id);
    }

    private static bool IsDeviceStub(PreviewLayerKind kind) =>
        kind is PreviewLayerKind.CameraStub
            or PreviewLayerKind.PhoneStub
            or PreviewLayerKind.CaptureCardStub
            or PreviewLayerKind.VirtualCameraStub;
}
