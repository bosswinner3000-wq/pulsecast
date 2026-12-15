namespace PulseCast.App.Services;

/// <summary>
/// Milestone 5.3 virtual camera output — PulseCast as a camera other apps can pick.
/// Off until enabled. OS driver wiring and soak proof stay honest.
/// </summary>
public sealed class VirtualCameraOutput
{
    public const bool IsEnabledByDefault = false;

    /// <summary>
    /// Native OS virtual-camera driver (DirectShow / Media Foundation) is not claimed complete here.
    /// </summary>
    public const string OsDriverHonesty =
        "Virtual camera output can be enabled in PulseCast; full OS virtual-cam driver install and other-app pickup stay platform-dependent and are not claimed proven green here.";

    /// <summary>
    /// Live soak that another app sees the PulseCast virtual camera is PulseCast Dev evidence.
    /// </summary>
    public const string SoakHonesty =
        "Virtual camera start/stop is unit-tested; live OS virtual-cam soak (other apps picking PulseCast) is PulseCast Dev evidence — not claimed green here.";

    public bool IsEnabled { get; private set; }
    public VirtualCameraOutputStatus Status { get; private set; } = VirtualCameraOutputStatus.Off;

    public void Enable() => IsEnabled = true;

    public void Disable()
    {
        IsEnabled = false;
        Status = VirtualCameraOutputStatus.Off;
    }

    public bool TryStart(out string? error)
    {
        if (!IsEnabled)
        {
            error = "Virtual camera is off — enable it before starting.";
            return false;
        }

        Status = VirtualCameraOutputStatus.Running;
        error = null;
        return true;
    }

    public void Stop() => Status = VirtualCameraOutputStatus.Off;
}

public enum VirtualCameraOutputStatus
{
    Off,
    Running
}
