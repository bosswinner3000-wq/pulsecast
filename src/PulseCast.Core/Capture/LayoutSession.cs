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
    private readonly object _gate = new();
    private readonly Dictionary<NamedLayoutKind, CameraPlacement> _cameraPlacement = new();
    private readonly Dictionary<string, string> _preferredModeByDevice = new(StringComparer.Ordinal);
    private readonly HashSet<string> _autoHiddenByScreen = new(StringComparer.Ordinal);

    public LayoutSession(PreviewLayerGraph graph, CameraDeviceHub? cameras = null)
    {
        _graph = graph ?? throw new ArgumentNullException(nameof(graph));
        _cameras = cameras;
        _current = NamedLayoutKind.Screen;
        _honestyNote = ScreenHonesty;
        _statusLine = "Layout: Screen";
        _graph.Changed += OnGraphChanged;
        if (_cameras is not null)
        {
            _cameras.Changed += OnCamerasChanged;
        }
    }

    public const string ScreenHonesty =
        "Layout: Screen — the big preview is your screen. No collection manager.";

    public const string ScreenCustomHonesty =
        "Layout: Custom — Screen is selected, but a device placeholder is visible.";

    public const string ScreenAndCameraWaitingHonesty =
        "Layout: Screen and camera — plug in a UVC webcam and it appears by plain name.";

    public const string CameraWaitingHonesty =
        "Layout: Camera — plug in a UVC webcam; only the modes it reports are listed.";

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

    /// <summary>Optional webcam id from Basic settings; otherwise the first listed webcam.</summary>
    public string? PreferredWebcamId
    {
        get
        {
            lock (_gate)
            {
                return _preferredWebcamId;
            }
        }
        set
        {
            lock (_gate)
            {
                _preferredWebcamId = value;
                _otherDeviceInSlot = false;
                _waitForPreferredWebcam = false;
            }
        }
    }

    /// <summary>True while a chosen or restored device holds the camera slot, even when unplugged.</summary>
    internal bool HoldsChosenCamera
    {
        get
        {
            lock (_gate) return _waitForPreferredWebcam;
        }
    }

    /// <summary>Uses this device, of any kind, in the camera slot and never swaps in another.</summary>
    internal void HoldChosenCamera(string deviceId, bool otherDevice = false)
    {
        lock (_gate)
        {
            _otherDeviceInSlot = otherDevice;
            _preferredWebcamId = deviceId;
            _waitForPreferredWebcam = true;
            _cameraExplicitlyUnbound = false;
        }
    }

    /// <summary>True when a phone, capture card, or virtual camera holds the camera slot.</summary>
    internal bool OtherDeviceInSlot
    {
        get { lock (_gate) return _otherDeviceInSlot; }
    }

    private bool _otherDeviceInSlot;

    internal IReadOnlyList<PreviewLayer> Layers => _graph.Layers;

    /// <summary>Reapplies the current layout without showing or recreating the camera layer.</summary>
    internal void ReapplyKeepingCameraState() => Apply(Current, keepCameraState: true);

    /// <summary>Remember the user's CAMERA MODE choice for this device across layout/hot-plug.</summary>
    public void RememberCameraMode(string deviceId, string? modeLabel)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        lock (_gate)
        {
            if (string.IsNullOrWhiteSpace(modeLabel))
            {
                _preferredModeByDevice.Remove(deviceId);
                return;
            }

            _preferredModeByDevice[deviceId] = modeLabel;
        }
    }

    /// <summary>Preferred reported mode for <paramref name="device"/>, or AutoPick when unset/unavailable.</summary>
    public CameraCaptureMode? ResolvePreferredMode(CameraDeviceInfo device)
    {
        ArgumentNullException.ThrowIfNull(device);
        if (device.Modes.Count == 0)
        {
            return null;
        }

        string? remembered;
        lock (_gate)
        {
            _preferredModeByDevice.TryGetValue(device.Id, out remembered);
        }

        if (!string.IsNullOrWhiteSpace(remembered))
        {
            var match = device.Modes.FirstOrDefault(m =>
                string.Equals(m.IdentityKey, remembered, StringComparison.Ordinal)
                || string.Equals(m.DisplayLabel, remembered, StringComparison.Ordinal));
            if (match is not null)
            {
                return match;
            }
        }

        return CameraCaptureMode.AutoPick(device.Modes);
    }

    /// <summary>True when the CAMERA picker is explicitly (none); layouts must not auto-bind.</summary>
    public bool CameraExplicitlyUnbound
    {
        get
        {
            lock (_gate)
            {
                return _cameraExplicitlyUnbound;
            }
        }
        set
        {
            lock (_gate)
            {
                _cameraExplicitlyUnbound = value;
            }
        }
    }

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
    private string? _preferredWebcamId;
    private bool _cameraExplicitlyUnbound;
    private bool _applying;

    public void DetachCameras()
    {
        if (_cameras is not null)
        {
            _cameras.Changed -= OnCamerasChanged;
        }

        _graph.Changed -= OnGraphChanged;
    }

    public void Apply(NamedLayoutKind kind) => Apply(kind, keepCameraState: false);

    // keepCameraState leaves a hidden or removed camera layer as the user left it.
    private void Apply(NamedLayoutKind kind, bool keepCameraState)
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
                        EnsureCamera(pip: true, keepCameraState);
                        break;
                    case NamedLayoutKind.Camera:
                        EnsureCamera(pip: false, keepCameraState);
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

    private void OnCamerasChanged()
    {
        NamedLayoutKind current;
        lock (_gate)
        {
            current = _current;
        }

        if (current is NamedLayoutKind.ScreenAndCamera or NamedLayoutKind.Camera)
        {
            Apply(current, keepCameraState: true);
        }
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

    private void EnsureCamera(bool pip, bool keepCameraState)
    {
        var layout = pip ? NamedLayoutKind.ScreenAndCamera : NamedLayoutKind.Camera;
        var camera = _graph.Layers.FirstOrDefault(l => l.Kind == PreviewLayerKind.CameraStub);
        if (camera is null && keepCameraState)
        {
            _honestyNote = pip ? ScreenAndCameraWaitingHonesty : CameraWaitingHonesty;
            _statusLine = pip ? "Layout: Screen and camera" : "Layout: Camera";
            return;
        }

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

        var bound = BindCameraLayer(camera);
        if (bound)
        {
            if (!camera.HasLiveCapture)
            {
                _honestyNote = pip
                    ? $"Layout: Screen and camera — {camera.DisplayName} (placeholder; {PreviewLayer.PreviewCaptureInactiveHonesty})."
                    : $"Layout: Camera — {camera.DisplayName} (placeholder; {PreviewLayer.PreviewCaptureInactiveHonesty}).";
            }
            else
            {
                var mode = string.IsNullOrWhiteSpace(camera.BoundModeLabel)
                    ? "reported modes when available"
                    : camera.BoundModeLabel;
                _honestyNote = pip
                    ? $"Layout: Screen and camera — {camera.DisplayName} ({mode})."
                    : $"Layout: Camera — {camera.DisplayName} ({mode}).";
            }

            _statusLine = pip ? "Layout: Screen and camera" : "Layout: Camera";
        }
        else
        {
            CameraLayerBinder.Unbind(camera);
            _honestyNote = pip ? ScreenAndCameraWaitingHonesty : CameraWaitingHonesty;
            _statusLine = pip ? "Layout: Screen and camera" : "Layout: Camera";
        }

        if (!keepCameraState)
        {
            _graph.SetVisible(camera.Id, true);
        }

        _graph.Select(camera.Id);
        _graph.NotifyMutated();
    }

    private bool BindCameraLayer(PreviewLayer camera)
    {
        if (_cameras is null || CameraExplicitlyUnbound)
        {
            return false;
        }

        var preferredId = PreferredWebcamId;
        var preferred = !string.IsNullOrWhiteSpace(preferredId)
            ? _cameras.FindById(preferredId!)
            : null;
        if (preferred is not null && (preferred.Kind == CameraDeviceKind.Webcam || _waitForPreferredWebcam))
        {
            CameraLayerBinder.BindListedDevice(
                camera,
                preferred,
                ResolvePreferredMode(preferred));
            return camera.IsBoundToDevice;
        }

        if (_waitForPreferredWebcam)
        {
            // A chosen or restored camera that is missing must not be swapped for another one.
            CameraLayerBinder.Unbind(camera);
            return false;
        }

        var fallback = _cameras.OfKind(CameraDeviceKind.Webcam).FirstOrDefault();
        if (fallback is null)
        {
            CameraLayerBinder.Unbind(camera);
            return false;
        }

        CameraLayerBinder.BindListedDevice(camera, fallback, ResolvePreferredMode(fallback));
        return camera.IsBoundToDevice;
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

    private bool _waitForPreferredWebcam;

    internal sealed record State(
        NamedLayoutKind Current,
        string? PreferredWebcamId,
        bool CameraExplicitlyUnbound,
        Dictionary<string, string> Modes,
        Dictionary<NamedLayoutKind, CameraPlacement> Placements,
        HashSet<string> AutoHidden,
        bool OtherDeviceInSlot = false);

    internal State ExportState()
    {
        lock (_gate)
        {
            RememberCameraPlacement(_current);
            return new State(
                _current,
                _preferredWebcamId,
                _cameraExplicitlyUnbound,
                new Dictionary<string, string>(_preferredModeByDevice, StringComparer.Ordinal),
                new Dictionary<NamedLayoutKind, CameraPlacement>(_cameraPlacement),
                new HashSet<string>(_autoHiddenByScreen, StringComparer.Ordinal),
                _otherDeviceInSlot);
        }
    }

    /// <summary>Restores saved state over an already rebuilt graph without hiding or moving layers.</summary>
    internal void ImportState(State state)
    {
        lock (_gate)
        {
            _current = state.Current;
            _preferredWebcamId = state.PreferredWebcamId;
            _waitForPreferredWebcam = state.PreferredWebcamId is not null;
            _otherDeviceInSlot = state.OtherDeviceInSlot && state.PreferredWebcamId is not null;
            _cameraExplicitlyUnbound = state.CameraExplicitlyUnbound;
            _preferredModeByDevice.Clear();
            foreach (var (id, mode) in state.Modes) _preferredModeByDevice[id] = mode;
            _cameraPlacement.Clear();
            foreach (var (kind, placement) in state.Placements) _cameraPlacement[kind] = placement;
            _autoHiddenByScreen.Clear();
            _autoHiddenByScreen.UnionWith(state.AutoHidden);
        }

        if (state.Current != NamedLayoutKind.Screen)
        {
            Apply(state.Current, keepCameraState: true);
        }
        else
        {
            lock (_gate)
            {
                ApplyScreenHonesty();
            }

            Changed?.Invoke();
        }
    }

    internal readonly record struct CameraPlacement(float X, float Y, float Width, float Height);
}
