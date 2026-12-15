namespace PulseCast.App.Capture;

/// <summary>
/// Short overlay list for the large preview. Add-source UI uses
/// <see cref="SourceCatalog"/> plain names; crop/opacity stay in the light inspector.
/// </summary>
public sealed class PreviewLayerGraph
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
        if (kind == PreviewLayerKind.Image && !layer.TryGetSource(out _, out _, out _))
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
        if (!TryGet(id, out var layer) || layer is null)
        {
            return;
        }

        layer.X = x;
        layer.Y = y;
        layer.ClampGeometry();
        RaiseChanged();
    }

    public void ResizeLayer(string id, float width, float height)
    {
        if (!TryGet(id, out var layer) || layer is null)
        {
            return;
        }

        layer.Width = width;
        layer.Height = height;
        layer.ClampGeometry();
        RaiseChanged();
    }

    public void SetVisible(string id, bool visible)
    {
        if (!TryGet(id, out var layer) || layer is null)
        {
            return;
        }

        layer.Visible = visible;
        RaiseChanged();
    }

    public void SetOpacity(string id, float opacity)
    {
        if (!TryGet(id, out var layer) || layer is null)
        {
            return;
        }

        layer.Opacity = opacity;
        layer.ClampGeometry();
        RaiseChanged();
    }

    public void SetCrop(string id, float left, float top, float right, float bottom)
    {
        if (!TryGet(id, out var layer) || layer is null)
        {
            return;
        }

        layer.CropLeft = left;
        layer.CropTop = top;
        layer.CropRight = right;
        layer.CropBottom = bottom;
        layer.ClampCrop();
        RaiseChanged();
    }

    public void SetText(string id, string text)
    {
        if (!TryGet(id, out var layer) || layer is null)
        {
            return;
        }

        layer.TextContent = string.IsNullOrWhiteSpace(text) ? "Text" : text.Trim();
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

    /// <summary>Snapshot for the encode/preview thread — avoids holding the UI lock while blitting.</summary>
    public PreviewLayer[] SnapshotVisible()
    {
        lock (_gate)
        {
            return _layers.Where(l => l.Visible).ToArray();
        }
    }

    /// <summary>Layer fields were mutated in place (e.g. preview drag); notify listeners.</summary>
    public void NotifyMutated()
    {
        if (Selected is not null)
        {
            Selected.ClampGeometry();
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
