namespace PulseCast.App.Capture;

/// <summary>
/// Second portrait canvas (Milestone 2.3). Same layer sources as landscape, with
/// its own crop of the base frame and its own per-layer layout. Not Studio Mode.
/// Milestone 5.2 sends this canvas via Also send to when dual output is enabled.
/// </summary>
public sealed partial class VerticalCanvas
{
    public const string DualDestinationHonesty =
        "Also send to routes this vertical canvas to a second destination; landscape stays on the primary. Live dual-destination receiver testing is still pending.";

    public const string RecordingHonesty =
        "Save a copy records the landscape canvas. To record a separate vertical file, choose Record to this PC under Also send to.";

    private readonly Dictionary<string, VerticalLayerPlacement> _placements = new(StringComparer.Ordinal);
    private readonly object _gate = new();
    private int _enabled;
    private float _cropLeft;
    private float _cropTop;
    private float _cropRight;
    private float _cropBottom;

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
    public float CropLeft
    {
        get { lock (_gate) { return _cropLeft; } }
    }

    public float CropTop
    {
        get { lock (_gate) { return _cropTop; } }
    }

    public float CropRight
    {
        get { lock (_gate) { return _cropRight; } }
    }

    public float CropBottom
    {
        get { lock (_gate) { return _cropBottom; } }
    }

    public bool Enabled
    {
        get => Volatile.Read(ref _enabled) != 0;
        set => Volatile.Write(ref _enabled, value ? 1 : 0);
    }

    public event Action? Changed;

    public void SetCrop(float left, float top, float right, float bottom)
    {
        lock (_gate)
        {
            _cropLeft = left;
            _cropTop = top;
            _cropRight = right;
            _cropBottom = bottom;
            ClampCrop_NoLock();
        }

        Changed?.Invoke();
    }

    /// <summary>Snapshot crop insets for the capture pump so UI writes cannot tear a compose.</summary>
    public void CopyCrop(out float left, out float top, out float right, out float bottom)
    {
        lock (_gate)
        {
            left = _cropLeft;
            top = _cropTop;
            right = _cropRight;
            bottom = _cropBottom;
        }
    }

    public VerticalLayerPlacement EnsurePlacement(PreviewLayer layer)
    {
        ArgumentNullException.ThrowIfNull(layer);
        if (IsCameraOnly && layer.Kind == PreviewLayerKind.CameraStub) return CameraOnlyPlacement(layer.Id);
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
        if (TrySetCameraOnlyPlacement(layerId, placement)) return;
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

    public void PrunePlacements(IEnumerable<string> liveLayerIds)
    {
        ArgumentNullException.ThrowIfNull(liveLayerIds);
        var live = liveLayerIds as HashSet<string> ?? new HashSet<string>(liveLayerIds, StringComparer.Ordinal);
        var removed = false;
        lock (_gate)
        {
            foreach (var id in _placements.Keys.ToArray())
            {
                if (!live.Contains(id))
                {
                    _placements.Remove(id);
                    removed = true;
                }
            }
        }

        if (removed)
        {
            Changed?.Invoke();
        }
    }

    public void NotifyMutated() => Changed?.Invoke();

    private void ClampCrop_NoLock()
    {
        _cropLeft = Math.Clamp(_cropLeft, 0f, 0.9f);
        _cropTop = Math.Clamp(_cropTop, 0f, 0.9f);
        _cropRight = Math.Clamp(_cropRight, 0f, 0.9f);
        _cropBottom = Math.Clamp(_cropBottom, 0f, 0.9f);
        if (_cropLeft + _cropRight >= 0.95f)
        {
            var scale = 0.94f / (_cropLeft + _cropRight);
            _cropLeft *= scale;
            _cropRight *= scale;
        }

        if (_cropTop + _cropBottom >= 0.95f)
        {
            var scale = 0.94f / (_cropTop + _cropBottom);
            _cropTop *= scale;
            _cropBottom *= scale;
        }
    }
}
