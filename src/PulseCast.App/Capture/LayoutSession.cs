namespace PulseCast.App.Capture;

/// <summary>
/// Applies a named layout to the preview layer graph. No scene collections —
/// just Screen / Screen and camera / Camera.
/// </summary>
public sealed class LayoutSession
{
    private readonly PreviewLayerGraph _graph;
    private readonly object _gate = new();
    private readonly Dictionary<NamedLayoutKind, CameraPlacement> _cameraPlacement = new();
    private readonly HashSet<string> _autoHiddenByScreen = new(StringComparer.Ordinal);

    public LayoutSession(PreviewLayerGraph graph)
    {
        _graph = graph ?? throw new ArgumentNullException(nameof(graph));
        _current = NamedLayoutKind.Screen;
        _honestyNote = ScreenHonesty;
        _statusLine = "Layout: Screen";
        _graph.Changed += OnGraphChanged;
    }

    public const string ScreenHonesty =
        "Layout: Screen — the big preview is your screen. No collection manager.";

    public const string ScreenCustomHonesty =
        "Layout: Custom — Screen is selected, but a device placeholder is visible.";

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
    private bool _applying;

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
            _applying = true;
            try
            {
                RememberCameraPlacement(_current);
                if (_current == NamedLayoutKind.Screen && kind != NamedLayoutKind.Screen)
                {
                    RestoreAutoHiddenDeviceStubs();
                }

                _current = kind;
                switch (kind)
                {
                    case NamedLayoutKind.Screen:
                        HideDeviceStubs();
                        ApplyScreenHonesty();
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
            finally
            {
                _applying = false;
            }
        }

        Changed?.Invoke();
    }

    private void OnGraphChanged()
    {
        if (_applying)
        {
            return;
        }

        var honestyChanged = false;
        lock (_gate)
        {
            if (_current != NamedLayoutKind.Screen)
            {
                return;
            }

            var previousStatus = _statusLine;
            var previousHonesty = _honestyNote;
            ApplyScreenHonesty();
            honestyChanged = previousStatus != _statusLine || previousHonesty != _honestyNote;
        }

        if (honestyChanged)
        {
            Changed?.Invoke();
        }
    }

    private void HideDeviceStubs()
    {
        _autoHiddenByScreen.Clear();
        foreach (var layer in _graph.Layers)
        {
            if (!IsDeviceStub(layer.Kind) || !layer.Visible)
            {
                continue;
            }

            _autoHiddenByScreen.Add(layer.Id);
            _graph.SetVisible(layer.Id, false);
        }
    }

    private void RestoreAutoHiddenDeviceStubs()
    {
        foreach (var id in _autoHiddenByScreen)
        {
            if (_graph.Layers.Any(layer => layer.Id == id))
            {
                _graph.SetVisible(id, true);
            }
        }

        _autoHiddenByScreen.Clear();
    }

    private void EnsureCamera(bool pip)
    {
        var layout = pip ? NamedLayoutKind.ScreenAndCamera : NamedLayoutKind.Camera;
        var camera = _graph.Layers.FirstOrDefault(l => l.Kind == PreviewLayerKind.CameraStub);
        if (camera is null)
        {
            camera = _graph.AddFromCatalog(PreviewLayerKind.CameraStub);
        }

        if (_cameraPlacement.TryGetValue(layout, out var saved))
        {
            _graph.SetGeometry(camera.Id, saved.X, saved.Y, saved.Width, saved.Height);
        }
        else if (pip)
        {
            _graph.SetGeometry(camera.Id, 0.68f, 0.62f, 0.28f, 0.32f);
            RememberCameraPlacement(layout);
        }
        else
        {
            _graph.SetGeometry(camera.Id, 0f, 0f, 1f, 1f);
            RememberCameraPlacement(layout);
        }

        _graph.SetVisible(camera.Id, true);
        _graph.Select(camera.Id);
    }

    private void RememberCameraPlacement(NamedLayoutKind layout)
    {
        if (layout is not NamedLayoutKind.ScreenAndCamera and not NamedLayoutKind.Camera)
        {
            return;
        }

        var camera = _graph.Layers.FirstOrDefault(l => l.Kind == PreviewLayerKind.CameraStub);
        if (camera is null)
        {
            return;
        }

        _cameraPlacement[layout] = new CameraPlacement(camera.X, camera.Y, camera.Width, camera.Height);
    }

    private void ApplyScreenHonesty()
    {
        if (_graph.Layers.Any(layer => IsDeviceStub(layer.Kind) && layer.Visible))
        {
            _honestyNote = ScreenCustomHonesty;
            _statusLine = "Layout: Custom";
            return;
        }

        _honestyNote = ScreenHonesty;
        _statusLine = "Layout: Screen";
    }

    private static bool IsDeviceStub(PreviewLayerKind kind) =>
        kind is PreviewLayerKind.CameraStub
            or PreviewLayerKind.PhoneStub
            or PreviewLayerKind.CaptureCardStub
            or PreviewLayerKind.VirtualCameraStub;

    private readonly record struct CameraPlacement(float X, float Y, float Width, float Height);
}
