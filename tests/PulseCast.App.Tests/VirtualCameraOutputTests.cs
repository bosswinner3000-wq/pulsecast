using PulseCast.App.Services;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Milestone 5.3: Virtual camera output — off until enabled; OS gaps honest.</summary>
public class VirtualCameraOutputTests
{
    [Fact]
    public void Defaults_Off_UntilEnabled()
    {
        var cam = new VirtualCameraOutput();
        Assert.False(cam.IsEnabled);
        Assert.False(VirtualCameraOutput.IsEnabledByDefault);
        Assert.Equal(VirtualCameraOutputStatus.Off, cam.Status);
        Assert.False(cam.TryStart(out var error));
        Assert.Contains("off", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Enable_Starts_AndStopReturnsOff()
    {
        var cam = new VirtualCameraOutput();
        cam.Enable();
        Assert.True(cam.IsEnabled);
        Assert.True(cam.TryStart(out var error));
        Assert.Null(error);
        Assert.Equal(VirtualCameraOutputStatus.Running, cam.Status);

        cam.Stop();
        Assert.Equal(VirtualCameraOutputStatus.Off, cam.Status);
        Assert.True(cam.IsEnabled);
    }

    [Fact]
    public void Disable_Stops_AndBlocksStart()
    {
        var cam = new VirtualCameraOutput();
        cam.Enable();
        Assert.True(cam.TryStart(out _));
        cam.Disable();

        Assert.False(cam.IsEnabled);
        Assert.Equal(VirtualCameraOutputStatus.Off, cam.Status);
        Assert.False(cam.TryStart(out var error));
        Assert.Contains("off", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Honesty_DocumentsOsVirtualCamAndSoakGaps()
    {
        Assert.Contains("OS", VirtualCameraOutput.OsDriverHonesty, StringComparison.Ordinal);
        Assert.Contains("virtual", VirtualCameraOutput.OsDriverHonesty, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("soak", VirtualCameraOutput.SoakHonesty, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Dev", VirtualCameraOutput.SoakHonesty, StringComparison.Ordinal);
        Assert.Contains("not claimed proven green", VirtualCameraOutput.OsDriverHonesty, StringComparison.OrdinalIgnoreCase);
    }
}
