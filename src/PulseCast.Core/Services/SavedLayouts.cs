using System.Text.Json;
using System.Text.Json.Serialization;
using PulseCast.App.Capture;
using PulseCast.App.Capture.Camera;

namespace PulseCast.App.Services;

/// <summary>
/// Allowlisted contents of <c>pulsecast-layouts.json</c>. Never add stream keys, destinations,
/// or server addresses. The screen or window is not saved because Windows gives it no stable id.
/// </summary>
internal sealed class SavedLayoutFile
{
    public int Version { get; set; }
    public NamedLayoutKind Layout { get; set; }
    public string? CameraId { get; set; }
    public string? PreferredWebcamId { get; set; }
    /// <summary>
    /// True when <see cref="PreferredWebcamId"/> is a phone, capture card, or virtual camera.
    /// Always written, so a missing value marks a file from an earlier build.
    /// </summary>
    public bool? OtherDeviceAsCamera { get; set; }
    public bool CameraOff { get; set; }
    public bool PhoneOff { get; set; }
    public List<SavedCameraMode> CameraModes { get; set; } = [];
    public List<SavedCameraPlacement> CameraPlacements { get; set; } = [];
    public SavedCrop? VerticalCrop { get; set; }
    public List<SavedLayer> Layers { get; set; } = [];
}

internal sealed class SavedCameraMode
{
    public string DeviceId { get; set; } = string.Empty;
    public string Mode { get; set; } = string.Empty;
}

internal sealed class SavedCameraPlacement
{
    public NamedLayoutKind Layout { get; set; }
    public SavedRect Rect { get; set; } = new();
}

internal sealed class SavedLayer
{
    public PreviewLayerKind Kind { get; set; }
    public bool Visible { get; set; } = true;
    public bool HiddenByScreenLayout { get; set; }
    public SavedRect Rect { get; set; } = new();
    public SavedCrop Crop { get; set; } = new();
    public float Opacity { get; set; } = 1f;
    public string? Text { get; set; }
    public string? ImagePath { get; set; }
    public string? DeviceId { get; set; }
    public string? Mode { get; set; }
    public SavedRect? VerticalRect { get; set; }
    public SavedCrop? VerticalCrop { get; set; }
}

internal sealed class SavedRect
{
    public float X { get; set; }
    public float Y { get; set; }
    public float Width { get; set; } = 0.3f;
    public float Height { get; set; } = 0.3f;
}

internal sealed class SavedCrop
{
    public float Left { get; set; }
    public float Top { get; set; }
    public float Right { get; set; }
    public float Bottom { get; set; }
}

/// <summary>
/// Restores the layout, layers, and camera choice at startup and saves them after changes.
/// A saved camera that is missing stays remembered and binds when it appears.
/// </summary>
internal sealed class SavedLayouts : IDisposable
{
    internal const int CurrentVersion = 1;
    internal const int MaxLayers = 100;
    internal const int MaxTextLength = 1000;
    private const int MaxModes = 50;
    private const int MaxIdLength = 1024;
    private const long MaxFileBytes = 1024 * 1024;

    internal const string CorruptNotice = "Your saved layout couldn't be read, so PulseCast started with the default layout.";
    internal const string NewerNotice = "Your saved layout is from a newer PulseCast. It was kept, but layout changes won't be saved.";
    internal const string UnavailableNotice = "Your saved layout couldn't be opened. Layout changes won't be saved this time.";
    internal const string MissingCameraNotice = "Your saved camera isn't connected. PulseCast will use it when you plug it in, or you can pick another.";

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    private readonly StreamService _service;
    private readonly CameraLayoutController _cameras;
    private readonly string _path;
    private readonly Func<IEnumerable<string?>> _secrets;
    private readonly TimeSpan _delay;
    private readonly object _gate = new();
    private readonly object _writeGate = new();
    // Never call into the engine while holding _gate; engine events take it.
    private readonly Dictionary<string, (string DeviceId, string? Mode)> _missing = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (string DeviceId, string Mode)> _pendingModes = new(StringComparer.Ordinal);
    private readonly object _bindGate = new();
    private int _deferMissingNotice;
    private readonly Timer _timer;
    private string? _lastWritten;
    // Safe Mode neither reads nor touches the file, so a bad layout cannot block startup.
    private bool _canSave = !SafeMode.IsActive;
    private bool _disposed;
    private int _retries;

    public SavedLayouts(
        StreamService service,
        CameraLayoutController cameras,
        string? path = null,
        Func<IEnumerable<string?>>? secrets = null,
        TimeSpan? delay = null)
    {
        _service = service;
        _cameras = cameras;
        _path = path ?? DefaultPath;
        _secrets = secrets ?? (() => []);
        _delay = delay ?? TimeSpan.FromSeconds(1);
        _timer = new Timer(_ =>
        {
            try
            {
                // Another program may hold the file briefly.
                if (!Save() && Interlocked.Increment(ref _retries) <= 5) Schedule();
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or JsonException) { }
        });
    }

    /// <summary>Beside <c>pulsecast.json</c>, which installed builds keep outside the updated folder.</summary>
    public static string DefaultPath => Path.Combine(AppDataPaths.DataDirectory, AppDataPaths.LayoutsFileName);

    /// <summary>Loads saved state into a fresh session. Returns a notice to show, if any.</summary>
    public string? Load()
    {
        if (SafeMode.IsActive) return null;

        SavedLayoutFile? file = null;
        string? notice = null;
        try
        {
            var info = new FileInfo(_path);
            if (info.Exists)
            {
                if (info.Length > MaxFileBytes) throw new InvalidDataException();
                var raw = File.ReadAllText(_path);
                using (var doc = JsonDocument.Parse(raw))
                {
                    if (doc.RootElement.ValueKind != JsonValueKind.Object
                        || !doc.RootElement.TryGetProperty(nameof(SavedLayoutFile.Version), out var v)
                        || v.ValueKind != JsonValueKind.Number
                        || !v.TryGetInt32(out var version) || version < 1)
                    {
                        throw new InvalidDataException();
                    }

                    if (version > CurrentVersion)
                    {
                        _canSave = false;
                        notice = NewerNotice;
                    }
                }

                if (_canSave)
                {
                    file = JsonSerializer.Deserialize<SavedLayoutFile>(raw, Options) ?? throw new InvalidDataException();
                    Validate(file);
                }
            }
        }
        catch (InvalidDataException)
        {
            file = null;
            notice = SetAside();
        }
        catch (JsonException)
        {
            file = null;
            notice = SetAside();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            file = null;
            _canSave = false;
            notice = UnavailableNotice;
        }

        var deferred = false;
        if (file is not null)
        {
            var listing = _service.Cameras.IsListing;
            Restore(file);
            deferred = listing;
            if (!listing && AnyCameraMissing()) notice = MissingCameraNotice;
        }

        _lastWritten = Serialize(Capture());
        _service.Layers.Changed += Schedule;
        _service.Layouts.Changed += Schedule;
        _service.Vertical.Changed += Schedule;
        _service.Cameras.Changed += OnCamerasChanged;
        _cameras.CameraChosen += OnCameraChosen;
        _cameras.PhoneChosen += OnDeviceChosen;
        _cameras.IsAwaitingSavedDevice = IsAwaiting;
        // Catch a listing that finished before the subscription.
        OnCamerasChanged();
        if (deferred)
        {
            if (!_service.Cameras.IsListing)
            {
                OnCamerasChanged();
                if (AnyCameraMissing()) notice = MissingCameraNotice;
            }
            else
            {
                Volatile.Write(ref _deferMissingNotice, 1);
                OnCamerasChanged();
            }
        }

        return notice;
    }

    /// <summary>Raised, possibly off the UI thread, when a notice had to wait for camera listing.</summary>
    public event Action<string>? NoticeReady;

    /// <summary>Call when the secrets provider's values change, so saved text is checked again.</summary>
    public void SecretsChanged() => Schedule();

    private bool AnyCameraMissing()
    {
        // The browser phone is always absent at launch, so it is not reported missing.
        const string browser = PulseCast.App.Capture.Phone.PhoneCameraFeed.DeviceId;
        var chosen = _cameras.ChosenCameraId;
        if (chosen is not null && chosen != browser && _service.Cameras.FindById(chosen) is null) return true;
        var live = _service.Layers.Layers;
        lock (_gate) return live.Any(l => _missing.TryGetValue(l.Id, out var m) && m.DeviceId != browser && !l.IsBoundToDevice);
    }

    /// <summary>Writes now if anything changed. Returns false when the write failed.</summary>
    public bool Save()
    {
        // Separate from _gate: graph events take _gate while holding engine locks.
        lock (_writeGate)
        {
            if (Volatile.Read(ref _disposed) || !_canSave) return true;
            string? temp = null;
            try
            {
                var json = Serialize(Capture());
                if (json == _lastWritten) return true;
                temp = $"{_path}.{Guid.NewGuid():N}.tmp";
                File.WriteAllText(temp, json);
                File.Move(temp, _path, overwrite: true);
                _lastWritten = json;
                _retries = 0;
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                try { if (temp is not null) File.Delete(temp); }
                catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
                return false;
            }
        }
    }

    public void Dispose()
    {
        _service.Layers.Changed -= Schedule;
        _service.Layouts.Changed -= Schedule;
        _service.Vertical.Changed -= Schedule;
        _service.Cameras.Changed -= OnCamerasChanged;
        _cameras.CameraChosen -= OnCameraChosen;
        _cameras.PhoneChosen -= OnDeviceChosen;
        _cameras.IsAwaitingSavedDevice = null;
        try { Save(); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or JsonException) { }
        lock (_writeGate)
        lock (_gate)
        {
            _disposed = true;
            _timer.Dispose();
        }
    }

    private void Schedule()
    {
        lock (_gate)
        {
            if (!_disposed && _canSave) _timer.Change(_delay, Timeout.InfiniteTimeSpan);
        }
    }

    private bool IsAwaiting(string layerId)
    {
        lock (_gate) return _missing.ContainsKey(layerId);
    }

    private void OnCameraChosen() =>
        OnDeviceChosen(_cameras.ChosenCameraId is { } id ? _service.Cameras.FindById(id) : null);

    private void OnDeviceChosen(CameraDeviceInfo? chosen)
    {
        var layers = _service.Layers.Layers;
        // Read before locking: a camera refresh holds the layout lock and then takes _gate.
        var slotDevice = _service.Layouts.PreferredWebcamId;
        lock (_bindGate)
        lock (_gate)
        {
            foreach (var layer in layers)
            {
                var replaced = chosen is null || CameraLayerBinder.KindForLayer(layer.Kind) == chosen.Kind
                    || (layer.Kind == PreviewLayerKind.CameraStub && chosen.Id == slotDevice);
                if (replaced) _pendingModes.Remove(layer.Id);
                if (replaced || layer.IsBoundToDevice)
                {
                    _missing.Remove(layer.Id);
                }
            }
        }

        Schedule();
    }

    private void OnCamerasChanged()
    {
        var listed = !_service.Cameras.IsListing;
        var bound = false;
        lock (_bindGate)
        {
            foreach (var layer in _service.Layers.Layers)
            {
                (string DeviceId, string? Mode) saved;
                (string DeviceId, string Mode) pending;
                bool missing, waiting;
                lock (_gate)
                {
                    missing = _missing.TryGetValue(layer.Id, out saved);
                    waiting = _pendingModes.TryGetValue(layer.Id, out pending);
                }

                if (missing && TryBind(layer, saved.DeviceId, saved.Mode))
                {
                    lock (_gate) _missing.Remove(layer.Id);
                    bound = true;
                }
                else if (waiting)
                {
                    if (layer.BoundDeviceId != pending.DeviceId || layer.BoundModeKey is not null)
                    {
                        lock (_gate) _pendingModes.Remove(layer.Id);
                    }
                    else if (_service.Cameras.FindById(pending.DeviceId) is { Modes.Count: > 0 })
                    {
                        lock (_gate) _pendingModes.Remove(layer.Id);
                        bound |= TryBind(layer, pending.DeviceId, pending.Mode);
                    }
                }
            }
        }

        if (bound) _service.Layers.NotifyMutated();

        if (listed && Interlocked.Exchange(ref _deferMissingNotice, 0) == 1 && AnyCameraMissing())
        {
            NoticeReady?.Invoke(MissingCameraNotice);
        }
    }

    private string SetAside()
    {
        try
        {
            File.Move(_path, _path + ".corrupt", overwrite: true);
            return CorruptNotice;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _canSave = false;
            return UnavailableNotice;
        }
    }

    private static void Validate(SavedLayoutFile file)
    {
        if (file.Layers is null || file.CameraModes is null || file.CameraPlacements is null
            || file.Layers.Count > MaxLayers || file.CameraModes.Count > MaxModes || file.CameraPlacements.Count > 3
            || !Enum.IsDefined(file.Layout)
            || !ValidId(file.CameraId) || !ValidId(file.PreferredWebcamId)
            || file.CameraModes.Any(m => m is null || string.IsNullOrWhiteSpace(m.DeviceId) || !ValidId(m.DeviceId) || !ValidId(m.Mode))
            || file.CameraPlacements.Any(p => p is null || p.Rect is null || !Enum.IsDefined(p.Layout))
            || file.Layers.Any(l => l is null || l.Rect is null || l.Crop is null || !Enum.IsDefined(l.Kind)
                || !ValidId(l.DeviceId) || !ValidId(l.Mode) || l.Text?.Length > MaxTextLength
                || !float.IsFinite(l.Opacity) || !Finite(l.Rect) || !Finite(l.Crop)
                || !Finite(l.VerticalRect) || !Finite(l.VerticalCrop))
            || file.CameraPlacements.Any(p => !Finite(p.Rect)) || !Finite(file.VerticalCrop))
        {
            throw new InvalidDataException();
        }
    }

    private static bool Finite(SavedRect? r) => r is null || float.IsFinite(r.X + r.Y + r.Width + r.Height);

    private static bool Finite(SavedCrop? c) => c is null || float.IsFinite(c.Left + c.Top + c.Right + c.Bottom);

    private static bool ValidId(string? id) =>
        id is null || (id.Length <= MaxIdLength && !id.Contains("://", StringComparison.Ordinal));

    private void Restore(SavedLayoutFile file)
    {
        var graph = _service.Layers;
        var hidden = new HashSet<string>(StringComparer.Ordinal);
        foreach (var saved in file.Layers)
        {
            var layer = graph.AddFromCatalog(saved.Kind);
            layer.Visible = saved.Visible;
            (layer.X, layer.Y, layer.Width, layer.Height) = (saved.Rect.X, saved.Rect.Y, saved.Rect.Width, saved.Rect.Height);
            (layer.CropLeft, layer.CropTop, layer.CropRight, layer.CropBottom) =
                (saved.Crop.Left, saved.Crop.Top, saved.Crop.Right, saved.Crop.Bottom);
            layer.Opacity = saved.Opacity;
            layer.ClampGeometry();
            if (saved.Kind == PreviewLayerKind.Text && !string.IsNullOrWhiteSpace(saved.Text))
            {
                layer.TextContent = saved.Text.Trim();
            }

            if (saved.Kind == PreviewLayerKind.Image && saved.ImagePath is { } imagePath)
            {
                // A bad picture only affects its own layer.
                graph.RestoreImage(layer, imagePath);
            }

            if (saved.HiddenByScreenLayout) hidden.Add(layer.Id);

            if (saved.VerticalRect is { } rect)
            {
                var crop = saved.VerticalCrop ?? new SavedCrop();
                _service.Vertical.SetPlacement(layer.Id, new VerticalLayerPlacement
                {
                    X = rect.X, Y = rect.Y, Width = rect.Width, Height = rect.Height,
                    CropLeft = crop.Left, CropTop = crop.Top, CropRight = crop.Right, CropBottom = crop.Bottom
                });
            }

            // CameraOff beside a chosen phone or card keeps only the camera slot empty.
            if ((!file.CameraOff || (saved.Kind != PreviewLayerKind.CameraStub && !string.IsNullOrWhiteSpace(file.CameraId)))
                && !string.IsNullOrWhiteSpace(saved.DeviceId)
                && CameraLayerBinder.KindForLayer(saved.Kind) is not null
                && !TryBind(layer, saved.DeviceId, saved.Mode))
            {
                _missing[layer.Id] = (saved.DeviceId, saved.Mode);
            }
        }

        if (file.VerticalCrop is { } c) _service.Vertical.SetCrop(c.Left, c.Top, c.Right, c.Bottom);

        var modes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var m in file.CameraModes)
        {
            if (!string.IsNullOrWhiteSpace(m.Mode)) modes[m.DeviceId] = m.Mode;
        }

        var placements = new Dictionary<NamedLayoutKind, LayoutSession.CameraPlacement>();
        foreach (var p in file.CameraPlacements)
        {
            placements[p.Layout] = new(p.Rect.X, p.Rect.Y, p.Rect.Width, p.Rect.Height);
        }

        var preferred = string.IsNullOrWhiteSpace(file.PreferredWebcamId) ? null : file.PreferredWebcamId;
        if (preferred is null && !file.CameraOff)
        {
            // Keep the camera the layout picked automatically last time.
            preferred = file.Layers.FirstOrDefault(l => l.Kind == PreviewLayerKind.CameraStub)?.DeviceId;
            if (string.IsNullOrWhiteSpace(preferred)) preferred = null;
        }

        // Earlier builds saved a chosen phone or card without giving it a place.
        var otherInSlot = file.OtherDeviceAsCamera == true;
        if (file.OtherDeviceAsCamera is null && preferred is null && !file.CameraOff && !string.IsNullOrWhiteSpace(file.CameraId)
            && !file.Layers.Any(l => l.DeviceId == file.CameraId && CameraLayerBinder.KindForLayer(l.Kind) is not null))
        {
            preferred = file.CameraId;
            otherInSlot = _service.Cameras.FindById(preferred)?.Kind != CameraDeviceKind.Webcam;
        }

        // Keep the layer's mode so it survives an unplug and replug.
        if (preferred is not null && !modes.ContainsKey(preferred)
            && file.Layers.FirstOrDefault(l => l.Kind == PreviewLayerKind.CameraStub && l.DeviceId == preferred)?.Mode is { } layerMode
            && !string.IsNullOrWhiteSpace(layerMode))
        {
            modes[preferred] = layerMode;
        }

        _service.Layouts.ImportState(new LayoutSession.State(file.Layout, preferred, file.CameraOff, modes, placements, hidden, otherInSlot));
        foreach (var layer in graph.Layers.Where(l => l.IsBoundToDevice)) _missing.Remove(layer.Id);
        var chosen = !string.IsNullOrWhiteSpace(file.CameraId) ? file.CameraId : file.CameraOff ? null : preferred;
        // A restored phone is waited for when unplugged, like one chosen this session.
        var savedPhone = file.CameraOff && string.IsNullOrWhiteSpace(file.CameraId) ? null
            : file.Layers.FirstOrDefault(l => l.Kind == PreviewLayerKind.PhoneStub && !string.IsNullOrWhiteSpace(l.DeviceId));
        _cameras.RestoreCameraChoice(chosen, file.PhoneOff, savedPhone?.DeviceId);
        graph.NotifyMutated();
    }

    private bool TryBind(PreviewLayer layer, string deviceId, string? modeKey)
    {
        if (_service.Cameras.FindById(deviceId) is not { } device
            || !CanBind(layer.Kind, device))
        {
            return false;
        }

        if (device.Modes.Count == 0 && !string.IsNullOrWhiteSpace(modeKey))
        {
            // Modes may still be probing; keep the choice for when they arrive.
            _service.Layouts.RememberCameraMode(deviceId, modeKey);
            lock (_gate) _pendingModes[layer.Id] = (deviceId, modeKey);
        }

        var mode = device.Modes.FirstOrDefault(m => m.IdentityKey == modeKey) ?? _service.Layouts.ResolvePreferredMode(device);
        CameraLayerBinder.BindListedDevice(layer, device, mode);
        return true;
    }

    // The camera slot takes any chosen device. Facecams were once saved as capture cards.
    private static bool CanBind(PreviewLayerKind kind, CameraDeviceInfo device) =>
        kind == PreviewLayerKind.CameraStub
        || CameraLayerBinder.KindForLayer(kind) == device.Kind
        || (kind == PreviewLayerKind.CaptureCardStub && device.Kind == CameraDeviceKind.Webcam
            && CameraDeviceClassifier.IsFacecam(device.PlainName));

    private SavedLayoutFile Capture()
    {
        var state = _service.Layouts.ExportState();
        var secrets = _secrets().Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!.Trim()).ToArray();
        _service.Vertical.CopyCrop(out var left, out var top, out var right, out var bottom);
        var file = new SavedLayoutFile
        {
            Version = CurrentVersion,
            Layout = state.Current,
            CameraId = SafeId(_cameras.ChosenCameraId),
            PreferredWebcamId = SafeId(state.PreferredWebcamId),
            OtherDeviceAsCamera = state.OtherDeviceInSlot,
            CameraOff = state.CameraExplicitlyUnbound,
            PhoneOff = _cameras.PhoneLayersExplicitlyUnbound,
            VerticalCrop = new SavedCrop { Left = left, Top = top, Right = right, Bottom = bottom },
            CameraModes = state.Modes
                .Where(m => ValidId(m.Key) && ValidId(m.Value))
                .OrderBy(m => m.Key, StringComparer.Ordinal).Take(MaxModes)
                .Select(m => new SavedCameraMode { DeviceId = m.Key, Mode = m.Value }).ToList(),
            CameraPlacements = state.Placements.OrderBy(p => p.Key)
                .Select(p => new SavedCameraPlacement
                {
                    Layout = p.Key,
                    Rect = Rect(p.Value.X, p.Value.Y, p.Value.Width, p.Value.Height)
                }).ToList()
        };

        foreach (var layer in _service.Layers.Layers.Take(MaxLayers))
        {
            var (deviceId, mode) = (layer.BoundDeviceId, layer.BoundModeKey);
            lock (_gate)
            {
                if (deviceId is null && _missing.TryGetValue(layer.Id, out var missing)) (deviceId, mode) = missing;
                else if (mode is null && _pendingModes.TryGetValue(layer.Id, out var pending) && pending.DeviceId == deviceId) mode = pending.Mode;
            }

            deviceId ??= _cameras.AwaitedPhone(layer);
            if (deviceId is not null && mode is null) mode = state.Modes.GetValueOrDefault(deviceId);
            var saved = new SavedLayer
            {
                Kind = layer.Kind,
                Visible = layer.Visible,
                HiddenByScreenLayout = state.AutoHidden.Contains(layer.Id),
                Rect = Rect(layer.X, layer.Y, layer.Width, layer.Height),
                Crop = new SavedCrop { Left = layer.CropLeft, Top = layer.CropTop, Right = layer.CropRight, Bottom = layer.CropBottom },
                Opacity = layer.Opacity,
                Text = layer.Kind == PreviewLayerKind.Text ? SafeText(layer.TextContent, secrets) : null,
                // An empty path restores as an image to choose again, never as a plain color block.
                ImagePath = layer.Image is { } image
                    ? LayerImage.IsUsablePath(image.Path) && SafeText(image.Path, secrets) is not null ? image.Path : string.Empty
                    : null,
                DeviceId = SafeId(deviceId),
                Mode = SafeId(mode)
            };
            if (_service.Vertical.TryGetPlacement(layer.Id, out var v))
            {
                saved.VerticalRect = Rect(v.X, v.Y, v.Width, v.Height);
                saved.VerticalCrop = new SavedCrop { Left = v.CropLeft, Top = v.CropTop, Right = v.CropRight, Bottom = v.CropBottom };
            }

            file.Layers.Add(saved);
        }

        return file;
    }

    private static SavedRect Rect(float x, float y, float w, float h) => new() { X = x, Y = y, Width = w, Height = h };

    private static string? SafeId(string? id) => ValidId(id) ? id : null;

    /// <summary>Overlay text that holds a stream address or a current stream key is not saved.</summary>
    private static string? SafeText(string text, string[] secrets)
    {
        string[] schemes = ["rtmp://", "rtmps://", "rtmpt://", "srt://", "whip://"];
        if (schemes.Any(s => text.Contains(s, StringComparison.OrdinalIgnoreCase))
            || secrets.Any(s => text.Contains(s, StringComparison.Ordinal)))
        {
            return null;
        }

        return text.Length > MaxTextLength ? text[..MaxTextLength] : text;
    }

    private static string Serialize(SavedLayoutFile file) => JsonSerializer.Serialize(file, Options);
}
