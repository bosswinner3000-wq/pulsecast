namespace PulseCast.App.Services;

/// <summary>
/// Milestone 5.3 virtual camera output — PulseCast as a camera other apps can pick.
/// Off until enabled. This is an in-process frame slot; OS driver wiring stays honest.
/// </summary>
public sealed class VirtualCameraOutput : IDisposable
{
    public const bool IsEnabledByDefault = false;
    public const int MaxFrameBytes = 1920 * 1080 * 4;

    /// <summary>
    /// Native OS virtual-camera driver (DirectShow / Media Foundation) is not claimed complete here.
    /// </summary>
    public const string OsDriverHonesty =
        "Virtual camera output can be enabled in PulseCast as an in-process slot; full OS virtual-cam driver install and other-app pickup stay platform-dependent and are not claimed proven green here.";

    /// <summary>
    /// Live soak that another app sees the PulseCast virtual camera is not claimed proven green here.
    /// </summary>
    public const string SoakHonesty =
        "Virtual camera start/stop is unit-tested; live OS virtual-cam soak (other apps picking PulseCast) is not claimed proven green here.";

    private readonly object _gate = new();
    private byte[]? _latestFrame;
    private bool _disposed;

    public bool IsEnabled { get; private set; }
    public VirtualCameraOutputStatus Status { get; private set; } = VirtualCameraOutputStatus.Off;
    public bool HasFrame
    {
        get { lock (_gate) return _latestFrame is not null; }
    }

    public void Enable()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        IsEnabled = true;
    }

    public void Disable()
    {
        Stop();
        IsEnabled = false;
    }

    public bool TryStart(out string? error)
    {
        if (_disposed)
        {
            error = "Virtual camera is disposed.";
            return false;
        }

        if (!IsEnabled)
        {
            error = "Virtual camera is off — enable it before starting.";
            return false;
        }

        Status = VirtualCameraOutputStatus.Running;
        error = null;
        return true;
    }

    public void PushFrame(ReadOnlySpan<byte> bgra)
    {
        if (_disposed || Status != VirtualCameraOutputStatus.Running || bgra.Length == 0)
        {
            return;
        }

        var length = Math.Min(bgra.Length, MaxFrameBytes);
        lock (_gate)
        {
            if (_disposed || Status != VirtualCameraOutputStatus.Running)
            {
                return;
            }

            if (_latestFrame is null || _latestFrame.Length != length)
            {
                _latestFrame = new byte[length];
            }

            bgra.Slice(0, length).CopyTo(_latestFrame);
        }
    }

    public bool TryCopyLatest(Span<byte> destination, out int bytes)
    {
        lock (_gate)
        {
            if (_latestFrame is null)
            {
                bytes = 0;
                return false;
            }

            bytes = _latestFrame.Length;
            if (destination.Length < bytes)
            {
                return false;
            }

            _latestFrame.CopyTo(destination);
            return true;
        }
    }

    public void ClearFrame()
    {
        lock (_gate)
        {
            _latestFrame = null;
        }
    }

    public void Stop()
    {
        Status = VirtualCameraOutputStatus.Off;
        ClearFrame();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            IsEnabled = false;
            Status = VirtualCameraOutputStatus.Off;
            _latestFrame = null;
        }
    }
}

public enum VirtualCameraOutputStatus
{
    Off,
    Running
}
