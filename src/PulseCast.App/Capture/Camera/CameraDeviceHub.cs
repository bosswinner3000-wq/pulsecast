namespace PulseCast.App.Capture.Camera;

/// <summary>
/// Live device list with hot-plug refresh. Source/layout UI binds from here by plain name.
/// </summary>
public sealed class CameraDeviceHub : IDisposable
{
    private readonly ICameraDeviceEnumerator _enumerator;
    private readonly ICameraHotPlugWatcher _watcher;
    private readonly object _gate = new();
    private IReadOnlyList<CameraDeviceInfo> _devices = Array.Empty<CameraDeviceInfo>();
    private bool _disposed;

    public CameraDeviceHub(ICameraDeviceEnumerator enumerator, ICameraHotPlugWatcher watcher)
    {
        _enumerator = enumerator ?? throw new ArgumentNullException(nameof(enumerator));
        _watcher = watcher ?? throw new ArgumentNullException(nameof(watcher));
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
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _devices = snapshot;
        }

        Changed?.Invoke();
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
}
