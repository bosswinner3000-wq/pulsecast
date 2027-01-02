namespace PulseCast.App.Capture;

/// <summary>
/// Short overlay list for the large preview. Add-source UI uses
/// <see cref="SourceCatalog"/> plain names; crop/opacity stay in the light inspector.
/// </summary>
public sealed partial class PreviewLayerGraph
{
    public readonly record struct CatalogEntry(PreviewLayerKind Kind, string DisplayName)
    {
        public override string ToString() => DisplayName;
    }

    /// <summary>Legacy short overlay catalog (2.2). Prefer <see cref="SourceCatalog.Addable"/> in UI.</summary>
    public static readonly IReadOnlyList<CatalogEntry> Catalog = new[]
    {
        new CatalogEntry(PreviewLayerKind.CameraStub, "Your camera"),
        new CatalogEntry(PreviewLayerKind.Image, "Image"),
        new CatalogEntry(PreviewLayerKind.Text, "Text")
    };

    private readonly List<PreviewLayer> _layers = new();
    private readonly object _gate = new();
    private PreviewLayer? _selected;

    public event Action? Changed;

    public IReadOnlyList<PreviewLayer> Layers
    {
        get
        {
            lock (_gate)
            {
                return _layers.ToArray();
            }
        }
    }

    public PreviewLayer? Selected
    {
        get
        {
            lock (_gate)
            {
                return _selected;
            }
        }
    }

    public PreviewLayer AddFromSource(SourceKind sourceKind)
    {
        return AddFromCatalog(SourceCatalog.ToLayerKind(sourceKind));
    }

    public PreviewLayer AddFromCatalog(PreviewLayerKind kind)
    {
        var layer = PreviewLayer.CreateDefault(kind);
        if (kind == PreviewLayerKind.Image && !layer.HasLiveCapture)
        {
            // Built-in sample until the user picks a file — honest solid tile.
            layer.SetSolidSource(16, 16, 32, 140, 210);
        }

        lock (_gate)
        {
            _layers.Add(layer);
            _selected = layer;
        }

        RaiseChanged();
        return layer;
    }

    /// <summary>
    /// Adds a layer showing a picture file, sized to its shape. A file that can't be loaded
    /// still gets a layer, which draws nothing and explains why in <see cref="PreviewLayer.ImageIssue"/>.
    /// </summary>
    public PreviewLayer AddImage(string path)
    {
        var layer = PreviewLayer.CreateDefault(PreviewLayerKind.Image);
        var pending = LayerImage.Pending(path);
        layer.SetImage(pending);
        lock (_gate)
        {
            _layers.Add(layer);
            _selected = layer;
        }

        RaiseChanged();
        LoadImage(layer, pending, fit: true);
        return layer;
    }

    /// <summary>Replaces a layer's picture and keeps its placement.</summary>
    public void SetImage(string id, string path)
    {
        if (!TryGet(id, out var layer) || layer!.Kind != PreviewLayerKind.Image) return;
        var hadImage = layer.Image is not null;
        var pending = LayerImage.Pending(path);
        layer.ClearSource();
        lock (_gate) layer.SetImage(pending);
        layer.DropImageCaches();
        RaiseChanged();
        LoadImage(layer, pending, fit: !hadImage);
    }

    internal void RestoreImage(PreviewLayer layer, string path)
    {
        layer.ClearSource();
        if (path.Length == 0)
        {
            layer.SetImage(new LayerImage(path, null, LayerImage.NotSavedIssue));
            return;
        }

        var pending = LayerImage.Pending(path);
        layer.SetImage(pending);
        LoadImage(layer, pending, fit: false);
    }

    internal Func<string, long, LayerImage> ImageLoader { get; set; } = LayerImage.Load;

    /// <summary>Files are read off the caller's thread, so a slow drive cannot hold up the window.</summary>
    private void LoadImage(PreviewLayer layer, LayerImage pending, bool fit)
    {
        var start = (layer.Width, layer.Height);
        var load = ImageLoader;
        layer.ImageLoad = Services.DedicatedThread.Run(() =>
        {
            var image = load(pending.Path, ImageBudget(layer));
            lock (_gate)
            {
                if (!_layers.Contains(layer) || !ReferenceEquals(layer.Image, pending)) return;
                if (image.Picture is { } picture && picture.Pixels > ImageBudget(layer))
                    image = new LayerImage(image.Path, null, LayerImage.LimitIssue);
                if (fit && start == (layer.Width, layer.Height)) FitToImage(layer, image);
                layer.SetImage(image);
            }

            RaiseChanged();
        });
    }

    private long ImageBudget(PreviewLayer except)
    {
        lock (_gate)
        {
            return LayerImage.MaxTotalPixels - _layers.Where(l => !ReferenceEquals(l, except)).Sum(l => l.Image?.Picture?.Pixels ?? 0);
        }
    }

    private static void FitToImage(PreviewLayer layer, LayerImage image)
    {
        if (image.Picture is not { } picture) return;
        // Shape on a 16:9 canvas, inside a box a third of the canvas tall or 40% wide.
        var aspect = (double)picture.Width / picture.Height / (16d / 9d);
        var height = Math.Min(1d / 3, 0.4 / aspect);
        layer.Width = (float)(height * aspect);
        layer.Height = (float)height;
        layer.ClampGeometry();
    }

    /// <summary>Move toward the start of the list (drawn earlier / under later layers).</summary>
    public bool MoveEarlier(string id)
    {
        lock (_gate)
        {
            var index = _layers.FindIndex(l => l.Id == id);
            if (index <= 0)
            {
                return false;
            }

            (_layers[index - 1], _layers[index]) = (_layers[index], _layers[index - 1]);
        }

        RaiseChanged();
        return true;
    }

    /// <summary>Move toward the end of the list (drawn later / on top).</summary>
    public bool MoveLater(string id)
    {
        lock (_gate)
        {
            var index = _layers.FindIndex(l => l.Id == id);
            if (index < 0 || index >= _layers.Count - 1)
            {
                return false;
            }

            (_layers[index + 1], _layers[index]) = (_layers[index], _layers[index + 1]);
        }

        RaiseChanged();
        return true;
    }

    public bool Remove(string id)
    {
        lock (_gate)
        {
            var index = _layers.FindIndex(l => l.Id == id);
            if (index < 0)
            {
                return false;
            }

            var removed = _layers[index];
            _layers.RemoveAt(index);
            if (ReferenceEquals(_selected, removed))
            {
                _selected = _layers.Count > 0 ? _layers[^1] : null;
            }
        }

        RaiseChanged();
        return true;
    }

    public bool Select(string id)
    {
        lock (_gate)
        {
            var layer = _layers.Find(l => l.Id == id);
            if (layer is null)
            {
                return false;
            }

            _selected = layer;
        }

        RaiseChanged();
        return true;
    }

    public void MoveLayer(string id, float x, float y)
    {
        lock (_gate)
        {
            var layer = _layers.Find(l => l.Id == id);
            if (layer is null)
            {
                return;
            }

            layer.X = x;
            layer.Y = y;
            layer.ClampGeometry();
        }

        RaiseChanged();
    }

    public void ResizeLayer(string id, float width, float height)
    {
        lock (_gate)
        {
            var layer = _layers.Find(l => l.Id == id);
            if (layer is null)
            {
                return;
            }

            layer.Width = width;
            layer.Height = height;
            layer.ClampGeometry();
        }

        RaiseChanged();
    }

    public void SetVisible(string id, bool visible)
    {
        lock (_gate)
        {
            var layer = _layers.Find(l => l.Id == id);
            if (layer is null)
            {
                return;
            }

            layer.Visible = visible;
        }

        RaiseChanged();
    }

    /// <summary>
    /// Apply a preview drag/resize under the graph lock so compose snapshots
    /// cannot observe a half-finished geometry write.
    /// </summary>
    public void ApplyDrag(string id, PreviewLayerHitTest.Handle handle, float dx, float dy)
    {
        lock (_gate)
        {
            var layer = _layers.Find(l => l.Id == id);
            if (layer is null)
            {
                return;
            }

            PreviewLayerHitTest.ApplyDrag(layer, handle, dx, dy);
        }

        RaiseChanged();
    }

    /// <summary>Write normalized geometry under the graph lock so the capture pump can snapshot a consistent rect.</summary>
    public void SetGeometry(string id, float x, float y, float width, float height)
    {
        lock (_gate)
        {
            var layer = _layers.Find(l => l.Id == id);
            if (layer is null)
            {
                return;
            }

            layer.X = x;
            layer.Y = y;
            layer.Width = width;
            layer.Height = height;
            layer.ClampGeometry();
        }

        RaiseChanged();
    }

    public void SetOpacity(string id, float opacity)
    {
        lock (_gate)
        {
            var layer = _layers.Find(l => l.Id == id);
            if (layer is null)
            {
                return;
            }

            layer.Opacity = opacity;
            layer.ClampGeometry();
        }

        RaiseChanged();
    }

    public void SetCrop(string id, float left, float top, float right, float bottom)
    {
        lock (_gate)
        {
            var layer = _layers.Find(l => l.Id == id);
            if (layer is null)
            {
                return;
            }

            layer.CropLeft = left;
            layer.CropTop = top;
            layer.CropRight = right;
            layer.CropBottom = bottom;
            layer.ClampCrop();
        }

        RaiseChanged();
    }

    public void SetText(string id, string text)
    {
        lock (_gate)
        {
            var layer = _layers.Find(l => l.Id == id);
            if (layer is null)
            {
                return;
            }

            layer.TextContent = string.IsNullOrWhiteSpace(text) ? "Text" : text.Trim();
        }

        RaiseChanged();
    }

    public PreviewLayer? HitTest(float normalizedX, float normalizedY)
    {
        lock (_gate)
        {
            for (var i = _layers.Count - 1; i >= 0; i--)
            {
                var layer = _layers[i];
                if (!layer.Visible)
                {
                    continue;
                }

                if (normalizedX >= layer.X
                    && normalizedX <= layer.X + layer.Width
                    && normalizedY >= layer.Y
                    && normalizedY <= layer.Y + layer.Height)
                {
                    return layer;
                }
            }
        }

        return null;
    }

    /// <summary>Fade requests for whichever pump composes these layers.</summary>
    internal TimedFade Fade { get; } = new();

    internal bool HasVisibleLayers
    {
        get
        {
            lock (_gate)
            {
                foreach (var layer in _layers)
                {
                    if (layer.Visible)
                    {
                        return true;
                    }
                }

                return false;
            }
        }
    }

    /// <summary>Snapshot for the encode/preview thread — avoids holding the UI lock while blitting.</summary>
    public PreviewLayer[] SnapshotVisible()
    {
        lock (_gate)
        {
            return _layers.Where(l => l.Visible).ToArray();
        }
    }

    /// <summary>
    /// Paint snapshot for the capture pump: visibility, geometry, opacity, and crop
    /// copied under the graph lock so a layout switch cannot tear a compose.
    /// </summary>
    public VisibleLayerPaint[] SnapshotVisiblePaint()
    {
        lock (_gate)
        {
            return _layers
                .Where(l => l.Visible)
                .Select(l => new VisibleLayerPaint(
                    l,
                    l.X,
                    l.Y,
                    l.Width,
                    l.Height,
                    l.Opacity,
                    l.CropLeft,
                    l.CropTop,
                    l.CropRight,
                    l.CropBottom))
                .ToArray();
        }
    }

    public readonly record struct VisibleLayerPaint(
        PreviewLayer Layer,
        float X,
        float Y,
        float Width,
        float Height,
        float Opacity,
        float CropLeft,
        float CropTop,
        float CropRight,
        float CropBottom);

    /// <summary>Layer fields were mutated in place (e.g. preview drag); notify listeners.</summary>
    public void NotifyMutated()
    {
        lock (_gate)
        {
            _selected?.ClampGeometry();
        }

        RaiseChanged();
    }

    private bool TryGet(string id, out PreviewLayer? layer)
    {
        lock (_gate)
        {
            layer = _layers.Find(l => l.Id == id);
            return layer is not null;
        }
    }

    private void RaiseChanged() => Changed?.Invoke();
}
