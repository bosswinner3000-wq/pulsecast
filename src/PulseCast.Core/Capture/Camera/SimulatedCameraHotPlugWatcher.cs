namespace PulseCast.App.Capture.Camera;

/// <summary>Test/sim hot-plug: raise <see cref="DevicesChanged"/> when the test mutates the device list.</summary>
public sealed class SimulatedCameraHotPlugWatcher : ICameraHotPlugWatcher
{
    private bool _started;
    private bool _disposed;

    public event Action? DevicesChanged;

    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _started = true;
    }

    public void NotifyDevicesChanged()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_started)
        {
            Start();
        }

        DevicesChanged?.Invoke();
    }

    public void Dispose()
    {
        _disposed = true;
        DevicesChanged = null;
    }
}
