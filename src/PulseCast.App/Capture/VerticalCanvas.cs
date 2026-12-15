namespace PulseCast.App.Capture;

/// <summary>
/// Second portrait canvas (Milestone 2.3). Same layer sources as landscape, with
/// its own crop of the base frame and its own per-layer layout. Not Studio Mode.
/// Milestone 5.2 sends this canvas via Also send to when dual output is enabled.
/// </summary>
public sealed class VerticalCanvas
{
    public const string DualDestinationHonesty =
        "Also send to routes this vertical canvas to a second destination; landscape stays on the primary. Live receiver proof is PulseCast Dev soak evidence.";

    public const string RecordingHonesty =
        "Save a copy records the landscape canvas beside Go live. Vertical publish uses Also send to (Milestone 5.2); a separate vertical file is optional via Record to this PC on that lane later.";

    private readonly Dictionary<string, VerticalLayerPlacement> _placements = new(StringComparer.Ordinal);
    private readonly object _gate = new();
    private int _enabled;

    public VerticalCanvas(int width = 1080, int height = 1920)
    {
        if (width <= 0 || height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width));
        }

        if (width >= height)
        {
            throw new ArgumentException("Vertical canvas must be portrait (width < height).", nameof(width));
        }

        Width = BgraScaler.EvenFloor(width);
        Height = BgraScaler.EvenFloor(height);
    }

    public int Width { get; }
    public int Height { get; }

    /// <summary>Normalized crop of the landscape base before portrait fit.</summary>
    public float CropLeft { get; private set; }
    public float CropTop { get; private set; }
    public float CropRight { get; private set; }
    public float CropBottom { get; private set; }

    public bool Enabled
    {
        get => Volatile.Read(ref _enabled) != 0;
        set => Volatile.Write(ref _enabled, value ? 1 : 0);
    }

    public event Action? Changed;

    public void SetCrop(float left, float top, float right, float bottom)
    {
        CropLeft = left;
        CropTop = top;
        CropRight = right;
        CropBottom = bottom;
        ClampCrop();
        Changed?.Invoke();
    }

    public VerticalLayerPlacement EnsurePlacement(PreviewLayer layer)
    {
        ArgumentNullException.ThrowIfNull(layer);
        lock (_gate)
        {
            if (_placements.TryGetValue(layer.Id, out var existing))
            {
                return existing;
            }

            var created = VerticalLayerPlacement.CreateDefault(layer.Kind);
            created.Clamp();
            _placements[layer.Id] = created;
            return created;
        }
    }

    public void SetPlacement(string layerId, VerticalLayerPlacement placement)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(layerId);
        ArgumentNullException.ThrowIfNull(placement);
        placement.Clamp();
        lock (_gate)
        {
            _placements[layerId] = placement;
        }

        Changed?.Invoke();
    }

    public bool TryGetPlacement(string layerId, out VerticalLayerPlacement placement)
    {
        lock (_gate)
        {
            return _placements.TryGetValue(layerId, out placement!);
        }
    }

    public void RemovePlacement(string layerId)
    {
        lock (_gate)
        {
            _placements.Remove(layerId);
        }

        Changed?.Invoke();
    }

    public void NotifyMutated() => Changed?.Invoke();

    private void ClampCrop()
    {
        CropLeft = Math.Clamp(CropLeft, 0f, 0.9f);
        CropTop = Math.Clamp(CropTop, 0f, 0.9f);
        CropRight = Math.Clamp(CropRight, 0f, 0.9f);
        CropBottom = Math.Clamp(CropBottom, 0f, 0.9f);
        if (CropLeft + CropRight >= 0.95f)
        {
            var scale = 0.94f / (CropLeft + CropRight);
            CropLeft *= scale;
            CropRight *= scale;
        }

        if (CropTop + CropBottom >= 0.95f)
        {
            var scale = 0.94f / (CropTop + CropBottom);
            CropTop *= scale;
            CropBottom *= scale;
        }
    }
}
