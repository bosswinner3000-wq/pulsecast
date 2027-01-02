namespace PulseCast.App.Capture;

public sealed partial class PreviewLayerGraph
{
    /// <summary>Removes a layer and selects nothing, so a repeated removal takes no other layer.</summary>
    internal bool RemoveAndDeselect(string id)
    {
        lock (_gate)
        {
            var index = _layers.FindIndex(l => l.Id == id);
            if (index < 0) return false;
            if (ReferenceEquals(_selected, _layers[index])) _selected = null;
            _layers.RemoveAt(index);
        }

        RaiseChanged();
        return true;
    }

    /// <summary>Puts a removed layer back at its old place, keeping its visibility and binding.</summary>
    internal bool Restore(PreviewLayer layer, int index)
    {
        lock (_gate)
        {
            if (_layers.Exists(l => l.Id == layer.Id)) return false;
            _layers.Insert(Math.Clamp(index, 0, _layers.Count), layer);
            _selected = layer;
        }

        // A load dropped by the removal, or one that no longer fits, is read again.
        if (layer.Image is { } image && (layer.IsImageLoading || image.Picture?.Pixels > ImageBudget(layer)))
        {
            RestoreImage(layer, image.Path);
        }

        RaiseChanged();
        return true;
    }
}
