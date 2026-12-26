using PulseCast.App.Services;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Milestone 5.3: Virtual camera output — off until enabled; OS gaps honest.</summary>
public class VirtualCameraOutputTests
{
    [Fact]
    public void Defaults_Off_UntilEnabled()
    {
        using var cam = new VirtualCameraOutput();
        Assert.False(cam.IsEnabled);
        Assert.False(VirtualCameraOutput.IsEnabledByDefault);
        Assert.Equal(VirtualCameraOutputStatus.Off, cam.Status);
        Assert.False(cam.TryStart(out var error));
        Assert.Contains("off", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Enable_Starts_AndStopReturnsOff()
    {
        using var cam = new VirtualCameraOutput();
        cam.Enable();
        Assert.True(cam.IsEnabled);
        Assert.True(cam.TryStart(out var error));
        Assert.Null(error);
        Assert.Equal(VirtualCameraOutputStatus.Running, cam.Status);

        cam.PushFrame(new byte[] { 1, 2, 3, 4 });
        Assert.True(cam.HasFrame);

        cam.Stop();
        Assert.Equal(VirtualCameraOutputStatus.Off, cam.Status);
        Assert.True(cam.IsEnabled);
        Assert.False(cam.HasFrame);
    }

    [Fact]
    public void Disable_Stops_AndBlocksStart()
    {
        using var cam = new VirtualCameraOutput();
        cam.Enable();
        Assert.True(cam.TryStart(out _));
        cam.PushFrame(new byte[] { 9, 9, 9, 9 });
        cam.Disable();

        Assert.False(cam.IsEnabled);
        Assert.Equal(VirtualCameraOutputStatus.Off, cam.Status);
        Assert.False(cam.HasFrame);
        Assert.False(cam.TryStart(out var error));
        Assert.Contains("off", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Dispose_ClearsFrame_AndBlocksStart()
    {
        var cam = new VirtualCameraOutput();
        cam.Enable();
        Assert.True(cam.TryStart(out _));
        cam.PushFrame(new byte[] { 7, 7, 7, 7 });
        cam.Dispose();

        Assert.False(cam.HasFrame);
        Assert.Equal(VirtualCameraOutputStatus.Off, cam.Status);
        Assert.False(cam.TryStart(out var error));
        Assert.Contains("disposed", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Honesty_DocumentsOsVirtualCamAndSoakGaps()
    {
        Assert.Contains("OS", VirtualCameraOutput.OsDriverHonesty, StringComparison.Ordinal);
        Assert.Contains("virtual", VirtualCameraOutput.OsDriverHonesty, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("in-process", VirtualCameraOutput.OsDriverHonesty, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("soak", VirtualCameraOutput.SoakHonesty, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("not claimed proven green", VirtualCameraOutput.OsDriverHonesty, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("PulseCast Dev", VirtualCameraOutput.SoakHonesty, StringComparison.Ordinal);
        Assert.DoesNotContain("PulseCast Dev", VirtualCameraOutput.OsDriverHonesty, StringComparison.Ordinal);
    }
}
