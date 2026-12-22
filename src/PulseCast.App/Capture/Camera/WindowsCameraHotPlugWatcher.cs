using System.Runtime.Versioning;

namespace PulseCast.App.Capture.Camera;

/// <summary>
/// Hot-plug via WinRT <c>DeviceWatcher</c> for video capture devices when available.
/// Falls back to a no-op watcher with an honest backend note.
/// </summary>
[SupportedOSPlatform("windows10.0.19041")]
public sealed class WindowsCameraHotPlugWatcher : ICameraHotPlugWatcher
{
    private Windows.Devices.Enumeration.DeviceWatcher? _watcher;
    private bool _disposed;

    public event Action? DevicesChanged;

    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_watcher is not null || !OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            _watcher = Windows.Devices.Enumeration.DeviceInformation.CreateWatcher(
                Windows.Devices.Enumeration.DeviceClass.VideoCapture);
            _watcher.Added += (_, _) => DevicesChanged?.Invoke();
            _watcher.Removed += (_, _) => DevicesChanged?.Invoke();
            _watcher.Updated += (_, _) => DevicesChanged?.Invoke();
            _watcher.EnumerationCompleted += (_, _) => DevicesChanged?.Invoke();
            _watcher.Start();
        }
        catch (Exception ex) when (ex is TypeLoadException or NotSupportedException or MissingMethodException
                                       or InvalidOperationException or UnauthorizedAccessException
                                       or System.Runtime.InteropServices.COMException)
        {
            _watcher = null;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        DevicesChanged = null;
        if (_watcher is null)
        {
            return;
        }

        var watcher = _watcher;
        _watcher = null;
        // DeviceWatcher.Stop() can block under parallel CI load. Bound the wait so
        // testhost Dispose cannot pin the process past the hang timeout.
        var stop = Task.Run(() =>
        {
            try
            {
                if (watcher.Status is Windows.Devices.Enumeration.DeviceWatcherStatus.Started
                    or Windows.Devices.Enumeration.DeviceWatcherStatus.EnumerationCompleted
                    or Windows.Devices.Enumeration.DeviceWatcherStatus.Stopping)
                {
                    watcher.Stop();
                }
            }
            catch
            {
                // ignore shutdown races
            }
        });
        stop.Wait(TimeSpan.FromSeconds(2));
    }
}
