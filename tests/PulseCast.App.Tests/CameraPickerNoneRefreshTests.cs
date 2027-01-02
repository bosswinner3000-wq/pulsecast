using System.Drawing;
using PulseCast.App.Capture;
using PulseCast.App.Capture.Camera;
using PulseCast.App.Services;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Milestone 3.2 review: CAMERA picker (none) survives hot-plug refresh.</summary>
[Collection("PulseCastConfigFile")]
public class CameraPickerNoneRefreshTests
{
    [Fact]
    public void DeviceIndexAfterRefresh_KeepsExplicitNone()
    {
        var devices = new[] { "sim-uvc-webcam", "sim-uvc-camlink" };
        Assert.Equal(0, CameraPickerSelection.DeviceIndexAfterRefresh(true, null, devices));
        Assert.Equal(1, CameraPickerSelection.DeviceIndexAfterRefresh(false, null, devices));
        Assert.Equal(2, CameraPickerSelection.DeviceIndexAfterRefresh(false, "sim-uvc-camlink", devices));
    }

    [Fact]
    public void ModeIndexAfterRefresh_PrefersRememberedAdvertisedMode()
    {
        var modes = new[]
        {
            new CameraCaptureMode(1920, 1080, 30, "MJPG"),
            new CameraCaptureMode(1280, 720, 30, "MJPG"),
            new CameraCaptureMode(640, 480, 30, "YUY2")
        };

        Assert.Equal(1, CameraPickerSelection.ModeIndexAfterRefresh(modes, "720p · 30 fps"));
        Assert.Equal(0, CameraPickerSelection.ModeIndexAfterRefresh(modes, "4K · 30 fps"));
        Assert.Equal(0, CameraPickerSelection.ModeIndexAfterRefresh(modes, rememberedLabel: null));
    }
}
