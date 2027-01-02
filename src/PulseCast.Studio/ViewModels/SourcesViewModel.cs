using System.Collections.ObjectModel;
using PulseCast.App.Capture;
using PulseCast.App.Capture.Camera;
using PulseCast.App.Services;
using PulseCast.Studio.Mvvm;

namespace PulseCast.Studio.ViewModels;

public sealed class LayerItem : ObservableObject
{
    internal LayerItem(PreviewLayer layer) => Layer = layer;

    internal PreviewLayer Layer { get; }
    public string Name => Layer.DisplayName;
    public string Label => !Layer.Visible ? $"{Name} (hidden)"
        : SourcesViewModel.HasCameraIssue(Layer) ? $"No video: {Name}"
        : Layer.ImageIssue is null ? Name : $"{Name} (can't show)";
    public override string ToString() => Label;
    internal void Refresh() => Raise(string.Empty);
}

public sealed class CameraChoice
{
    internal CameraChoice(CameraDeviceItem item)
    {
        Item = item;
        Label = item.AwaitingDevices ? "Looking for cameras…" : item.Id is null ? "No camera" : item.Label;
    }

    internal CameraDeviceItem Item { get; }
    public string Label { get; }
    public override string ToString() => Label;
}

public sealed class CameraModeChoice
{
    internal CameraModeChoice(CameraModeItem item) => Item = item;
    internal CameraModeItem Item { get; }
    public override string ToString() => Item.Label;
}

/// <summary>One adjustable percentage of the selected source.</summary>
public sealed class LayerSlider(string label, double min, double max, Func<double> read, Action<double> write) : ObservableObject
{
    public string Label => label;
    public double Minimum => min;
    public double Maximum => max;
    public string ValueText => $"{Math.Round(read())}%";

    public double Value
    {
        get => Math.Clamp(read(), min, max);
        set
        {
            // The slider echoes values back while it rebinds; only real changes count.
            if (Math.Abs(value - Value) < 0.5) return;
            write(Math.Round(value));
            Refresh();
        }
    }

    internal void Refresh()
    {
        Raise(nameof(Value));
        Raise(nameof(ValueText));
    }
}

/// <summary>Layouts, cameras, and layers over the engine's layer graph.</summary>
public sealed partial class SourcesViewModel : ObservableObject, IDisposable
{
    private readonly StreamService _service;
    private readonly PreviewLayerGraph _graph;
    private readonly Action<Action> _post;
    private readonly int _uiThread = Environment.CurrentManagedThreadId;
    private readonly List<PreviewLayer> _watched = [];
    private NamedLayoutCatalog.Entry? _staged;
    private CameraChoice? _camera;
    private CameraModeChoice? _mode;
    private bool _filling;
    private bool _refreshing;
    private bool _adding;
    private bool _adjusting;
    private bool _editVertical;
    private bool _covered;
    private bool _disposed;
    private int _pending;
    private string? _textLayer;
    private string _text = string.Empty;
    private string _phoneNote = string.Empty;
    private CameraDeviceItem? _lastCamera;
    private string? _qrKey;

    internal SourcesViewModel(StreamService service, CameraLayoutController controller, Action<Action> post)
    {
        _service = service;
        _graph = service.Layers;
        Controller = controller;
        _post = post;

        Forward = new RelayCommand(() => WithSelected(l => _graph.MoveLater(l.Id)), () => SelectedIndex > 0);
        Backward = new RelayCommand(() => WithSelected(l => _graph.MoveEarlier(l.Id)),
            () => SelectedIndex >= 0 && SelectedIndex < Layers.Count - 1);
        Remove = new RelayCommand(() => WithSelected(RemoveSource), () => _graph.Selected is not null);
        ConnectUndo();
        ToggleAdd = new RelayCommand(() => Set(ref _adding, !_adding, nameof(IsAdding)));
        ToggleAdjust = new RelayCommand(() => Set(ref _adjusting, !_adjusting, nameof(IsAdjusting)));
        UseMyPhone = new RelayCommand(ConnectPhone);

        AddChoices = SourceCatalog.Addable
            .Select(e => new AddChoice(e.DisplayName, new RelayCommand(() => Add(e.Kind)))).ToList();

        Placement =
        [
            Geometry("Across", 0, 100, 0),
            Geometry("Down", 0, 100, 1),
            Geometry("Width", 5, 100, 2),
            Geometry("Height", 5, 100, 3)
        ];
        Crop = [CropSlider("Crop left", 0), CropSlider("Crop top", 1), CropSlider("Crop right", 2), CropSlider("Crop bottom", 3)];

        _graph.Changed += OnChanged;
        _service.Layouts.Changed += OnChanged;
        _service.Vertical.Changed += OnChanged;
        _service.Cameras.Changed += OnCamerasChanged;
        _service.PhoneCamera.Changed += OnChanged;
        RefreshCameras();
        Refresh();
    }

    public sealed record AddChoice(string Label, RelayCommand Add)
    {
        public string Name => $"Add {Label.ToLowerInvariant()}";
    }

    internal CameraLayoutController Controller { get; }
    internal PreviewLayerGraph Graph => _graph;
    internal event Action? Refreshed;

    public RelayCommand Forward { get; }
    public RelayCommand Backward { get; }
    public RelayCommand Remove { get; }
    public RelayCommand ToggleAdd { get; }
    public RelayCommand ToggleAdjust { get; }
    public RelayCommand UseMyPhone { get; }
    public IReadOnlyList<AddChoice> AddChoices { get; }
    public IReadOnlyList<LayerSlider> Placement { get; }
    public IReadOnlyList<LayerSlider> Crop { get; }

    /// <summary>Front to back, the reverse of the engine's paint order.</summary>
    public ObservableCollection<LayerItem> Layers { get; } = [];
    public bool IsEmpty => Layers.Count == 0;
    public bool IsAdding => _adding;
    public bool IsAdjusting => _adjusting;

    // Layout and camera

    public IReadOnlyList<NamedLayoutCatalog.Entry> Layouts => NamedLayoutCatalog.Entries;

    public NamedLayoutCatalog.Entry Layout
    {
        get => _staged is not null && _service.Studio.IsEnabled ? _staged : NamedLayoutCatalog.Get(_service.Layouts.Current);
        set
        {
            if (value is null || value == Layout) return;
            _staged = Controller.ChooseLayout(value, _service.Studio.IsEnabled) ? value : null;
            Refresh();
            LayoutChosen?.Invoke();
        }
    }

    internal event Action? LayoutChosen;

    /// <summary>Follows a layout staged or cleared elsewhere.</summary>
    internal void ShowStaged(NamedLayoutCatalog.Entry? staged)
    {
        if (staged is not null && staged.Kind == _service.Layouts.Current) staged = null;
        if (staged == _staged) return;
        _staged = staged;
        Raise(nameof(Layout));
        Raise(nameof(LayoutNote));
        Raise(nameof(HasLayoutNote));
    }

    public string LayoutNote
    {
        get
        {
            if (_staged is not null && _service.Studio.IsEnabled && _staged.Kind != _service.Layouts.Current)
                return "Viewers see this layout after you click Show this now.";
            return _service.Layouts.HonestyNote is LayoutSession.ScreenAndCameraWaitingHonesty or LayoutSession.CameraWaitingHonesty
                ? "Plug in a camera or choose one below."
                : string.Empty;
        }
    }

    public bool HasLayoutNote => LayoutNote.Length > 0;

    public IReadOnlyList<CameraChoice> Cameras { get; private set; } = [];
    public IReadOnlyList<CameraModeChoice> CameraModes { get; private set; } = [];
    public bool HasCameraModes => _mode?.Item.Mode is not null;

    public CameraChoice? Camera
    {
        get => _camera;
        set
        {
            if (_filling || value is null || ReferenceEquals(value, _camera) || value.Item.AwaitingDevices) return;
            _camera = value;
            _lastCamera = value.Item;
            FillModes();
            Controller.ApplyCamera(value.Item.Id, _mode?.Item.Mode);
            Refresh();
        }
    }

    public CameraModeChoice? CameraMode
    {
        get => _mode;
        set
        {
            if (_filling || value is null || ReferenceEquals(value, _mode) || value.Item.Mode is null) return;
            _mode = value;
            Controller.ApplyCameraMode(_camera?.Item.Id, value.Item.Mode);
            Refresh();
        }
    }

    private void RefreshCameras()
    {
        var choices = Controller.ListDevices(_lastCamera);
        var picked = choices.Items[choices.SelectedIndex];
        // An unplugged camera stays remembered, so it is picked again when it returns.
        if (picked.Id is not null || _lastCamera?.Id is null) _lastCamera = picked;
        Fill(() =>
        {
            // Unchanged entries keep their object, or the picker can go blank after a refresh.
            Cameras = choices.Items.Select(i => Cameras.FirstOrDefault(c => c.Item == i) ?? new CameraChoice(i)).ToList();
            _camera = Cameras[choices.SelectedIndex];
            Raise(nameof(Cameras));
            Raise(nameof(Camera));
        });
        FillModes();
    }

    private void FillModes()
    {
        var choices = Controller.ListModes(_camera?.Item.Id);
        Fill(() =>
        {
            CameraModes = choices.Items.Select(i => new CameraModeChoice(i)).ToList();
            _mode = CameraModes[choices.SelectedIndex];
            Raise(nameof(CameraModes));
            Raise(nameof(CameraMode));
            Raise(nameof(HasCameraModes));
        });
    }

    private void Fill(Action fill)
    {
        _filling = true;
        try { fill(); }
        finally { _filling = false; }
    }

    private void ConnectPhone()
    {
        var stopping = IsPhoneRunning && !_service.PhoneCamera.NeedsNewCode;
        var found = false;
        var view = Controller.UseMyPhone(id =>
        {
            found = true;
            Camera = Cameras.FirstOrDefault(c => c.Item.Id == id);
        });
        _phoneNote = found || stopping || (IsPhoneRunning && !_service.PhoneCamera.NeedsNewCode) ? string.Empty : view.Activity;
        Refresh();
    }

    // Browser phone camera. The pairing text and QR code hold the code, so they stay in this panel.
    public bool IsPhoneRunning => _service.PhoneCamera.IsRunning;
    public string PhoneError => _phoneNote;
    public bool HasPhoneError => _phoneNote.Length > 0;
    public string PhoneButtonLabel => Controller.PhoneButtonText;
    public string PhoneStatus => IsPhoneRunning ? ShownPhoneStatus : string.Empty;
    public System.Windows.Media.ImageSource? PhoneQr { get; private set; }
    public bool HasPhoneQr => PhoneQr is not null;

    private void RefreshPhoneQr()
    {
        var key = Controller.PhoneQrKey;
        if (key != _revealedKey) _revealedKey = null;
        if (IsPhoneMasked) key = null;
        if (key == _qrKey) return;
        _qrKey = key;
        PhoneQr = null;
        if (key is null || Controller.CreatePhoneQrPng() is not { } png) return;
        PhoneQr = QrImage(png);
    }

    internal static System.Windows.Media.ImageSource QrImage(byte[] png)
    {
        using var stream = new System.IO.MemoryStream(png);
        var image = new System.Windows.Media.Imaging.BitmapImage();
        image.BeginInit();
        image.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        return image;
    }

    // Layers

    internal void Add(SourceKind kind)
    {
        if (kind == SourceKind.Image)
        {
            if (!AddImage()) return;
        }
        else if (_graph.AddFromSource(kind) is var layer && CameraLayerBinder.KindForLayer(layer.Kind) is { } deviceKind)
        {
            var chosen = _camera?.Item.Id is { } id ? _service.Cameras.FindById(id) : null;
            if (chosen?.Kind == deviceKind) CameraLayerBinder.BindListedDevice(layer, chosen, _mode?.Item.Mode);
            else CameraLayerBinder.TryBindFromHub(layer, _service.Cameras, deviceKind);
            _graph.NotifyMutated();
        }

        _phoneNote = string.Empty;
        Set(ref _adding, false, nameof(IsAdding));
        Refresh();
    }

    private int SelectedIndex
    {
        get
        {
            var selected = _graph.Selected;
            for (var i = 0; i < Layers.Count; i++)
                if (ReferenceEquals(Layers[i].Layer, selected)) return i;
            return -1;
        }
    }

    public LayerItem? Selected
    {
        get => SelectedIndex is var i and >= 0 ? Layers[i] : null;
        set
        {
            if (_refreshing || value is null || ReferenceEquals(value.Layer, _graph.Selected)) return;
            _phoneNote = string.Empty;
            _graph.Select(value.Layer.Id);
        }
    }

    public bool HasSelection => _graph.Selected is not null;
    public bool CanAdjust => HasSelection || _editVertical;
    public bool IsText => _graph.Selected?.Kind == PreviewLayerKind.Text;
    public bool IsPhone => _graph.Selected?.Kind == PreviewLayerKind.PhoneStub;

    public bool IsLayerVisible
    {
        get => _graph.Selected?.Visible ?? false;
        set => WithSelected(l => { if (l.Visible != value) _graph.SetVisible(l.Id, value); });
    }

    public string LayerText
    {
        get => _text;
        set
        {
            if (!IsText || value == _text) return;
            // The engine trims text, so the box keeps its own copy while typing.
            _text = value ?? string.Empty;
            _graph.SetText(_graph.Selected!.Id, _text);
            Raise();
        }
    }

    public double Opacity
    {
        get => Math.Round((_graph.Selected?.Opacity ?? 1f) * 100);
        set => WithSelected(l => { if (Math.Abs(value - Opacity) >= 0.5) _graph.SetOpacity(l.Id, (float)(Math.Round(value) / 100)); });
    }

    public string OpacityText => $"{Opacity}%";

    public string LayerNote
    {
        get
        {
            if (_graph.Selected is not { } layer) return string.Empty;
            if (layer.Kind == PreviewLayerKind.Image) return DescribeImage(layer);
            if (CameraLayerBinder.KindForLayer(layer.Kind) is null) return string.Empty;
            if (layer.Kind == PreviewLayerKind.PhoneStub && (IsPhoneRunning || HasPhoneError)) return string.Empty;
            var vendor = string.IsNullOrWhiteSpace(layer.BoundVendorHonesty) ? string.Empty : " " + layer.BoundVendorHonesty;
            if (!layer.IsBoundToDevice)
            {
                return layer.Kind switch
                {
                    PreviewLayerKind.PhoneStub => "Click Use my phone to connect it.",
                    PreviewLayerKind.CaptureCardStub => "Plug in a capture card or choose one above.",
                    PreviewLayerKind.VirtualCameraStub => "Start a virtual camera app or choose one above.",
                    _ => "Plug in a camera or choose one above."
                } + " Until then viewers see a plain color block.";
            }

            if (layer.CaptureIssue is { Length: > 0 } issue) return CameraIssue(issue) + vendor;
            return (layer.HasLiveCapture ? "Video is coming in." : "Viewers see a plain color block until video comes in.") + vendor;
        }
    }

    public bool HasLayerNote => LayerNote.Length > 0;

    // Vertical output

    /// <summary>Follows the vertical preview, so dragging and the sliders edit the same picture.</summary>
    public bool EditVertical
    {
        get => _editVertical;
        internal set { if (Set(ref _editVertical, value)) Refresh(); }
    }

    internal (float X, float Y, float Width, float Height) BoxOf(PreviewLayer l)
    {
        if (!_editVertical) return (l.X, l.Y, l.Width, l.Height);
        var p = _service.Vertical.EnsurePlacement(l);
        return (p.X, p.Y, p.Width, p.Height);
    }

    internal PreviewLayerHitTest.Handle HitBox(PreviewLayer l, float x, float y)
    {
        if (IsReplacedSlot(l)) return PreviewLayerHitTest.Handle.None;
        if (!_editVertical) return PreviewLayerHitTest.Hit(l, x, y);
        if (!l.Visible) return PreviewLayerHitTest.Handle.None;
        var b = BoxOf(l);
        return PreviewLayerHitTest.HitGeometry(b.X, b.Y, b.Width, b.Height, x, y);
    }

    /// <summary>The empty camera slot is not drawn while another device stands in for it.</summary>
    internal bool IsReplacedSlot(PreviewLayer l) =>
        l.Kind == PreviewLayerKind.CameraStub && _service.Vertical.StandIn() is not null;

    /// <summary>Layers in the order the current view paints them, back to front.</summary>
    internal IEnumerable<PreviewLayer> PaintOrder()
    {
        var layers = _graph.Layers;
        if (!_editVertical && _service.Vertical.StandIn() is null) return layers;
        return layers.OrderBy(l => _service.Vertical.IsBackdrop(l) ? 0 : 1);
    }

    internal PreviewLayer? HitLayer(float x, float y)
    {
        var standIn = _service.Vertical.StandIn();
        if (!_editVertical && standIn is null) return _graph.HitTest(x, y);
        return PaintOrder().Reverse().FirstOrDefault(l =>
        {
            if (!l.Visible || (standIn is not null && l.Kind == PreviewLayerKind.CameraStub)) return false;
            var b = BoxOf(l);
            return x >= b.X && x <= b.X + b.Width && y >= b.Y && y <= b.Y + b.Height;
        });
    }

    internal void Drag(string id, PreviewLayerHitTest.Handle handle, float dx, float dy)
    {
        if (!_editVertical)
        {
            _graph.ApplyDrag(id, handle, dx, dy);
            return;
        }

        if (_graph.Layers.FirstOrDefault(l => l.Id == id) is not { } layer) return;
        PreviewLayerHitTest.ApplyDragGeometry(_service.Vertical.EnsurePlacement(layer), handle, dx, dy);
        _service.Vertical.NotifyMutated();
    }

    public string CropHeading => !_editVertical ? "Crop"
        : _service.Vertical.IsCameraOnly ? "Crop the camera in the vertical picture"
        : "Crop for the whole vertical picture";

    internal bool IsCovered
    {
        get => _covered;
        set
        {
            if (_covered == value) return;
            _covered = value;
            if (_removed is not null) { Refresh(); return; }
            Raise(nameof(CanRetryCamera));
            Refreshed?.Invoke();
        }
    }

    private LayerSlider Geometry(string label, double min, double max, int index) => new(label, min, max,
        () => ReadGeometry()[index] * 100,
        value => WithSelected(l =>
        {
            var g = ReadGeometry();
            g[index] = (float)(value / 100);
            if (_editVertical)
            {
                var p = _service.Vertical.EnsurePlacement(l);
                (p.X, p.Y, p.Width, p.Height) = (g[0], g[1], g[2], g[3]);
                _service.Vertical.SetPlacement(l.Id, p);
            }
            else
            {
                _graph.SetGeometry(l.Id, g[0], g[1], g[2], g[3]);
            }
        }));

    private float[] ReadGeometry()
    {
        if (_graph.Selected is not { } l) return [0, 0, 0.05f, 0.05f];
        if (!_editVertical) return [l.X, l.Y, l.Width, l.Height];
        var p = _service.Vertical.EnsurePlacement(l);
        return [p.X, p.Y, p.Width, p.Height];
    }

    private LayerSlider CropSlider(string label, int index) => new(label, 0, 90,
        () => ReadCrop()[index] * 100,
        value =>
        {
            var c = ReadCrop();
            c[index] = (float)(value / 100);
            if (_editVertical && _service.Vertical.IsCameraOnly)
            {
                if (VerticalCamera() is not { } camera) return;
                var p = _service.Vertical.EnsurePlacement(camera);
                (p.CropLeft, p.CropTop, p.CropRight, p.CropBottom) = (c[0], c[1], c[2], c[3]);
                _service.Vertical.SetPlacement(camera.Id, p);
            }
            else if (_editVertical) _service.Vertical.SetCrop(c[0], c[1], c[2], c[3]);
            else WithSelected(l => _graph.SetCrop(l.Id, c[0], c[1], c[2], c[3]));
        });

    private PreviewLayer? VerticalCamera()
    {
        if (_service.Vertical.StandIn() is { } standIn) return standIn;
        if (_graph.Selected is { Kind: PreviewLayerKind.CameraStub } selected) return selected;
        var cameras = _graph.Layers.Where(l => l.Kind == PreviewLayerKind.CameraStub).ToList();
        return cameras.FirstOrDefault(l => l.Visible) ?? cameras.FirstOrDefault();
    }

    private float[] ReadCrop()
    {
        if (_editVertical && _service.Vertical.IsCameraOnly)
        {
            if (VerticalCamera() is not { } camera) return [0, 0, 0, 0];
            var p = _service.Vertical.EnsurePlacement(camera);
            return [p.CropLeft, p.CropTop, p.CropRight, p.CropBottom];
        }

        if (_editVertical)
        {
            _service.Vertical.CopyCrop(out var left, out var top, out var right, out var bottom);
            return [left, top, right, bottom];
        }

        return _graph.Selected is { } l ? [l.CropLeft, l.CropTop, l.CropRight, l.CropBottom] : [0, 0, 0, 0];
    }

    // Refresh

    private void WithSelected(Action<PreviewLayer> act)
    {
        if (_graph.Selected is { } layer) act(layer);
    }

    private void OnCamerasChanged() => _post(() =>
    {
        if (_disposed) return;
        RefreshCameras();
        Controller.RefreshPhoneBindings();
        Refresh();
    });

    private void OnChanged()
    {
        if (Environment.CurrentManagedThreadId == _uiThread)
        {
            Refresh();
        }
        else if (Interlocked.Exchange(ref _pending, 1) == 0)
        {
            _post(() =>
            {
                Interlocked.Exchange(ref _pending, 0);
                Refresh();
            });
        }
    }

    internal void Refresh()
    {
        if (_disposed || _refreshing) return;
        _refreshing = true;
        try
        {
            RefreshPhoneQr();
            var layers = _graph.Layers;
            if (!_watched.SequenceEqual(layers)) Sync(layers);
            foreach (var item in Layers) item.Refresh();

            var selected = _graph.Selected;
            var text = selected?.Kind == PreviewLayerKind.Text ? selected.TextContent : string.Empty;
            var shown = string.IsNullOrWhiteSpace(_text) ? "Text" : _text.Trim();
            if (selected?.Id != _textLayer || (IsText && shown != text))
            {
                _textLayer = selected?.Id;
                _text = text;
            }

            if (_staged is not null && (!_service.Studio.IsEnabled || _staged.Kind == _service.Layouts.Current)) _staged = null;
            RefreshUndo();
            Raise(string.Empty);
            foreach (var slider in Placement.Concat(Crop)) slider.Refresh();
            Forward.RaiseCanExecuteChanged();
            Backward.RaiseCanExecuteChanged();
            Remove.RaiseCanExecuteChanged();
        }
        finally
        {
            _refreshing = false;
        }

        Refreshed?.Invoke();
    }

    private void Sync(IReadOnlyList<PreviewLayer> layers)
    {
        foreach (var layer in _watched) layer.CaptureIssueChanged -= OnChanged;
        _watched.Clear();
        foreach (var layer in layers)
        {
            layer.CaptureIssueChanged += OnChanged;
            _watched.Add(layer);
        }

        _service.Vertical.PrunePlacements(layers.Select(l => l.Id));

        // Reuse items so keyboard focus survives a reorder.
        var wanted = layers.Reverse().Select(l => Layers.FirstOrDefault(i => ReferenceEquals(i.Layer, l)) ?? new LayerItem(l)).ToList();
        for (var i = Layers.Count - 1; i >= 0; i--)
            if (!wanted.Contains(Layers[i])) Layers.RemoveAt(i);
        for (var i = 0; i < wanted.Count; i++)
        {
            var at = Layers.IndexOf(wanted[i]);
            if (at < 0) Layers.Insert(i, wanted[i]);
            else if (at != i) Layers.Move(at, i);
        }
    }

    public void Dispose()
    {
        _disposed = true;
        DisconnectUndo();
        _graph.Changed -= OnChanged;
        _service.Layouts.Changed -= OnChanged;
        _service.Vertical.Changed -= OnChanged;
        _service.Cameras.Changed -= OnCamerasChanged;
        _service.PhoneCamera.Changed -= OnChanged;
        _service.PhoneCamera.Stop();
        foreach (var layer in _watched) layer.CaptureIssueChanged -= OnChanged;
        _watched.Clear();
    }
}
