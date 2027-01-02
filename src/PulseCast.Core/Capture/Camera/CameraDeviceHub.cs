namespace PulseCast.App.Capture.Camera;

/// <summary>
/// Live device list with hot-plug refresh. Source/layout UI binds from here by plain name.
/// When a mode cache is supplied, modes are probed on a background worker after listing.
/// </summary>
public sealed class CameraDeviceHub : IDisposable
{
    private readonly ICameraDeviceEnumerator _enumerator;
    private readonly ICameraHotPlugWatcher _watcher;
    private readonly CameraModeProbeCache? _modeCache;
    private readonly object _gate = new();
    private IReadOnlyList<CameraDeviceInfo> _devices = Array.Empty<CameraDeviceInfo>();
    private CameraDeviceInfo? _extra;
    private bool _probing;
    private bool _probeAgain;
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

    internal bool ProbesModesInBackground => _modeCache is not null;

    public void Refresh()
    {
        if (_disposed)
        {
            return;
        }

        var snapshot = _enumerator.Enumerate() ?? Array.Empty<CameraDeviceInfo>();
        _modeCache?.PruneForRefresh(snapshot.Select(device => device.Id));
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _devices = WithExtra(_modeCache is null ? snapshot : ApplyCachedModes(snapshot));
        }

        Changed?.Invoke();
        ScheduleProbe();
    }

    /// <summary>Lists or removes the browser phone without enumerating hardware again.</summary>
    internal void SetExtraDevice(CameraDeviceInfo? device)
    {
        lock (_gate)
        {
            if (_disposed || (_extra is null && device is null))
            {
                return;
            }

            var previous = _extra?.Id;
            _extra = device;
            _devices = WithExtra(_devices.Where(d => d.Id != previous).ToArray());
        }

        Changed?.Invoke();
    }

    private IReadOnlyList<CameraDeviceInfo> WithExtra(IReadOnlyList<CameraDeviceInfo> devices) =>
        _extra is null ? devices : devices.Append(_extra).ToArray();

    public IEnumerable<CameraDeviceInfo> OfKind(CameraDeviceKind kind) =>
        Devices.Where(d => d.Kind == kind);

    public CameraDeviceInfo? FindById(string id) =>
        Devices.FirstOrDefault(d => string.Equals(d.Id, id, StringComparison.Ordinal));

    internal Task AcquireForCapture(string deviceId) =>
        _modeCache?.Acquire(deviceId) ?? Task.CompletedTask;

    internal void ReleaseFromCapture(string deviceId) => _modeCache?.Release(deviceId);

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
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

    private IReadOnlyList<CameraDeviceInfo> ApplyCachedModes(IReadOnlyList<CameraDeviceInfo> snapshot) =>
        snapshot.Select(device =>
        {
            if (device.Modes.Count > 0)
            {
                return device;
            }

            if (_modeCache!.TryGetCached(device.Id, out var cached))
            {
                return device with { Modes = cached.Modes, ModeProbeHResult = cached.FailureHResult };
            }

            // Keep the previous failure visible while the retry probe runs.
            var previous = _devices.FirstOrDefault(d => string.Equals(d.Id, device.Id, StringComparison.Ordinal));
            return previous?.ModeProbeHResult is int hresult
                ? device with { ModeProbeHResult = hresult }
                : device;
        }).ToArray();

    private void ScheduleProbe()
    {
        if (_modeCache is null)
        {
            return;
        }

        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            if (_probing)
            {
                _probeAgain = true;
                return;
            }

            _probing = true;
        }

        _ = Task.Run(ProbeLoop);
    }

    private void ProbeLoop()
    {
        while (true)
        {
            IReadOnlyList<CameraDeviceInfo> snapshot;
            lock (_gate)
            {
                _probeAgain = false;
                snapshot = _devices;
            }

            foreach (var device in snapshot)
            {
                if (Volatile.Read(ref _disposed))
                {
                    break;
                }

                if (device.Modes.Count > 0 || _modeCache!.IsActive(device.Id))
                {
                    continue;
                }

                try
                {
                    if (_modeCache.TryGetOrProbe(device.Id, out var probe))
                    {
                        PublishProbe(device.Id, probe);
                    }
                }
                catch
                {
                    // One failing device must not stop probing the others.
                }
            }

            lock (_gate)
            {
                if (!_probeAgain || _disposed)
                {
                    _probing = false;
                    return;
                }
            }
        }
    }

    private void PublishProbe(string deviceId, CameraModeProbeResult probe)
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            var next = _devices.ToArray();
            var index = Array.FindIndex(next, d => string.Equals(d.Id, deviceId, StringComparison.Ordinal));
            if (index < 0)
            {
                return;
            }

            var current = next[index];
            if (current.ModeProbeHResult == probe.FailureHResult && current.Modes.SequenceEqual(probe.Modes))
            {
                return;
            }

            next[index] = current with { Modes = probe.Modes, ModeProbeHResult = probe.FailureHResult };
            _devices = next;
        }

        Changed?.Invoke();
    }
}
