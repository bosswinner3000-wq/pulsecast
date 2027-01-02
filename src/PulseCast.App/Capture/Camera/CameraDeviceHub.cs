namespace PulseCast.App.Capture.Camera;

/// <summary>
/// Live device list with hot-plug refresh. Source/layout UI binds from here by plain name.
/// Mode probing for Media Foundation devices runs lazily on a worker and never reopens an
/// active capture camera.
/// </summary>
public sealed class CameraDeviceHub : IDisposable
{
    private readonly ICameraDeviceEnumerator _enumerator;
    private readonly ICameraHotPlugWatcher _watcher;
    private readonly CameraModeProbeCache? _modeCache;
    private readonly object _gate = new();
    private IReadOnlyList<CameraDeviceInfo> _devices = Array.Empty<CameraDeviceInfo>();
    private int _enrichmentGeneration;
    private bool _disposed;

    public CameraDeviceHub(ICameraDeviceEnumerator enumerator, ICameraHotPlugWatcher watcher)
        : this(enumerator, watcher, modeCache: null)
    {
    }

    internal CameraDeviceHub(
        ICameraDeviceEnumerator enumerator,
        ICameraHotPlugWatcher watcher,
        CameraModeProbeCache? modeCache)
    {
        _enumerator = enumerator ?? throw new ArgumentNullException(nameof(enumerator));
        _watcher = watcher ?? throw new ArgumentNullException(nameof(watcher));
        _modeCache = modeCache;
        _watcher.DevicesChanged += OnDevicesChanged;
        _watcher.Start();
        Refresh();
    }

    public string BackendDescription => _enumerator.BackendDescription;

    public IReadOnlyList<CameraDeviceInfo> Devices
    {
        get
        {
            lock (_gate)
            {
                return _devices;
            }
        }
    }

    public event Action? Changed;

    public void Refresh()
    {
        if (_disposed)
        {
            return;
        }

        var snapshot = _enumerator.Enumerate() ?? Array.Empty<CameraDeviceInfo>();
        int enrichmentGeneration;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _devices = snapshot;
            enrichmentGeneration = ++_enrichmentGeneration;
        }

        _modeCache?.RetainOnly(snapshot.Select(device => device.Id));
        Changed?.Invoke();
        ScheduleModeEnrichment(snapshot, enrichmentGeneration);
    }

    /// <summary>
    /// Marks a Media Foundation symbolic link as actively capturing so mode probes skip it.
    /// </summary>
    public void SetCaptureDeviceActive(string deviceId, bool active)
    {
        _modeCache?.SetActive(deviceId, active);
    }

    public IEnumerable<CameraDeviceInfo> OfKind(CameraDeviceKind kind) =>
        Devices.Where(d => d.Kind == kind);

    public CameraDeviceInfo? FindById(string id) =>
        Devices.FirstOrDefault(d => string.Equals(d.Id, id, StringComparison.Ordinal));

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _enrichmentGeneration++;
        }

        try { _watcher.DevicesChanged -= OnDevicesChanged; } catch { /* ignore */ }
        try { _watcher.Dispose(); } catch { /* ignore */ }
        Changed = null;
    }

    private void OnDevicesChanged()
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            Refresh();
        }
        catch (ObjectDisposedException)
        {
            // Hot-plug can race hub dispose; ignore the late refresh.
        }
    }

    private void ScheduleModeEnrichment(IReadOnlyList<CameraDeviceInfo> snapshot, int enrichmentGeneration)
    {
        if (_modeCache is null || snapshot.Count == 0)
        {
            return;
        }

        var pending = snapshot
            .Where(device =>
                device.IsMediaFoundationSymbolicLink
                && device.Modes.Count == 0
                && device.ModeProbeHResult is null
                && !_modeCache.IsActive(device.Id))
            .Select(device => device.Id)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (pending.Length == 0)
        {
            return;
        }

        _ = Task.Run(() => EnrichModes(pending, enrichmentGeneration));
    }

    private void EnrichModes(IReadOnlyList<string> deviceIds, int enrichmentGeneration)
    {
        var cache = _modeCache;
        if (cache is null)
        {
            return;
        }

        var changed = false;
        foreach (var deviceId in deviceIds)
        {
            if (_disposed)
            {
                return;
            }

            lock (_gate)
            {
                if (_disposed || enrichmentGeneration != _enrichmentGeneration)
                {
                    return;
                }
            }

            if (cache.IsActive(deviceId))
            {
                continue;
            }

            var probe = cache.GetOrProbe(deviceId);
            lock (_gate)
            {
                if (_disposed || enrichmentGeneration != _enrichmentGeneration)
                {
                    return;
                }

                var index = -1;
                for (var i = 0; i < _devices.Count; i++)
                {
                    if (string.Equals(_devices[i].Id, deviceId, StringComparison.Ordinal))
                    {
                        index = i;
                        break;
                    }
                }

                if (index < 0)
                {
                    continue;
                }

                var current = _devices[index];
                if (!current.IsMediaFoundationSymbolicLink
                    || (current.Modes.Count > 0 && current.ModeProbeHResult is null))
                {
                    continue;
                }

                var updated = current with
                {
                    Modes = probe.Modes,
                    ModeProbeHResult = probe.FailureHResult
                };
                if (ReferenceEquals(current, updated)
                    || (current.Modes.Count == updated.Modes.Count
                        && current.ModeProbeHResult == updated.ModeProbeHResult
                        && current.Modes.SequenceEqual(updated.Modes)))
                {
                    continue;
                }

                var next = _devices.ToArray();
                next[index] = updated;
                _devices = next;
                changed = true;
            }
        }

        if (changed && !_disposed)
        {
            Changed?.Invoke();
        }
    }
}
