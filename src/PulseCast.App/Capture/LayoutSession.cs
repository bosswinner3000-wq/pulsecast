namespace PulseCast.App.Capture;

/// <summary>
/// Applies a named layout to the preview layer graph. No scene collections —
/// just Screen / Screen and camera / Camera.
/// </summary>
public sealed class LayoutSession
{
    private readonly PreviewLayerGraph _graph;

    public LayoutSession(PreviewLayerGraph graph)
    {
        _graph = graph ?? throw new ArgumentNullException(nameof(graph));
        Current = NamedLayoutKind.Screen;
        HonestyNote = ScreenHonesty;
        StatusLine = "Layout: Screen";
    }

    public const string ScreenHonesty =
        "Layout: Screen — the big preview is your screen. No collection manager.";

    public const string ScreenAndCameraHonesty =
        "Layout: Screen and camera — camera is a placeholder until a live device is wired.";

    public const string CameraLayoutHonesty =
        "Layout: Camera — live camera is deferred; showing a full-frame placeholder.";

    public NamedLayoutKind Current { get; private set; }

    public string CurrentDisplayName => NamedLayoutCatalog.Get(Current).DisplayName;

    public string HonestyNote { get; private set; }

    public string StatusLine { get; private set; }

    public event Action? Changed;

    public void Apply(NamedLayoutKind kind)
    {
        Current = kind;
        switch (kind)
        {
            case NamedLayoutKind.Screen:
                HideDeviceStubs();
                HonestyNote = ScreenHonesty;
                StatusLine = "Layout: Screen";
                break;
            case NamedLayoutKind.ScreenAndCamera:
                EnsureCamera(pip: true);
                HonestyNote = ScreenAndCameraHonesty;
                StatusLine = "Layout: Screen and camera";
                break;
            case NamedLayoutKind.Camera:
                EnsureCamera(pip: false);
                HonestyNote = CameraLayoutHonesty;
                StatusLine = "Layout: Camera";
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(kind), kind, null);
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
        _graph.SetVisible(camera.Id, true);
        _graph.Select(camera.Id);
        _graph.NotifyMutated();
    }

    private static bool IsDeviceStub(PreviewLayerKind kind) =>
        kind is PreviewLayerKind.CameraStub
            or PreviewLayerKind.PhoneStub
            or PreviewLayerKind.CaptureCardStub
            or PreviewLayerKind.VirtualCameraStub;
}
