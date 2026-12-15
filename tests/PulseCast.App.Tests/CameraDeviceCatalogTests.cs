using PulseCast.App.Capture.Camera;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Milestone 3.2: plain-name UVC devices, reported modes, vendor honesty.</summary>
public class CameraDeviceCatalogTests
{
    [Fact]
    public void Mode_DisplayLabel_UsesPlainHighDef_NotBuriedFormatJargon()
    {
        var fourK = new CameraCaptureMode(3840, 2160, 30, "MJPG");
        Assert.Equal("4K · 30 fps", fourK.DisplayLabel);
        Assert.Equal("JPEG", fourK.BasicFormatLabel);

        var hd60 = new CameraCaptureMode(1920, 1080, 60, "NV12");
        Assert.Equal("1080p · 60 fps", hd60.DisplayLabel);
        Assert.Equal("NV12", hd60.BasicFormatLabel);
    }

    [Fact]
    public void Mode_DoesNotInventCapabilities_OnlyReportsConstructedValues()
    {
        var mode = new CameraCaptureMode(1280, 720, 30, "YUY2");
        Assert.Equal(1280, mode.Width);
        Assert.Equal(720, mode.Height);
        Assert.Equal(30, mode.FramesPerSecond);
        Assert.Equal("720p · 30 fps", mode.DisplayLabel);
        Assert.DoesNotContain("120", mode.DisplayLabel, StringComparison.Ordinal);
    }

    [Fact]
    public void SimulatedEnumerator_ListsUvcWebcamAndCaptureCard_ByPlainName()
    {
        var enumerator = SimulatedCameraDeviceEnumerator.CreateDemo();
        var devices = enumerator.Enumerate();

        var cam = Assert.Single(devices, d => d.Kind == CameraDeviceKind.Webcam);
        Assert.Equal("Logitech C920", cam.PlainName);
        Assert.True(cam.IsUvcClassCompliant);
        Assert.Contains(cam.Modes, m => m.DisplayLabel == "1080p · 30 fps");
        Assert.Contains(cam.Modes, m => m.DisplayLabel == "720p · 30 fps");
        Assert.DoesNotContain(cam.Modes, m => m.DisplayLabel.Contains("120", StringComparison.Ordinal));

        var card = Assert.Single(devices, d => d.Kind == CameraDeviceKind.CaptureCard);
        Assert.Equal("Elgato Cam Link 4K", card.PlainName);
        Assert.True(card.IsUvcClassCompliant);
        Assert.Contains(card.Modes, m => m.DisplayLabel == "4K · 30 fps");
        Assert.Contains(card.Modes, m => m.DisplayLabel == "1080p · 60 fps");
    }

    [Fact]
    public void SimulatedEnumerator_IncludesVirtualCamera_AndVendorNonUvcHonesty()
    {
        var enumerator = SimulatedCameraDeviceEnumerator.CreateDemo();
        var devices = enumerator.Enumerate();

        var virtualCam = Assert.Single(devices, d => d.Kind == CameraDeviceKind.VirtualCamera);
        Assert.Equal("OBS Virtual Camera", virtualCam.PlainName);

        var proprietary = Assert.Single(devices, d => !d.IsUvcClassCompliant);
        Assert.Contains("vendor", proprietary.VendorHonestyNote, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("driver", proprietary.VendorHonestyNote, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(devices, d => d.PlainName.Contains("\\\\", StringComparison.Ordinal));
        Assert.DoesNotContain(devices, d => d.PlainName.StartsWith("@device", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void AutoPickMode_PrefersSensibleDefault_FromReportedModesOnly()
    {
        var modes = new[]
        {
            new CameraCaptureMode(3840, 2160, 30, "MJPG"),
            new CameraCaptureMode(1920, 1080, 30, "MJPG"),
            new CameraCaptureMode(1920, 1080, 60, "NV12"),
            new CameraCaptureMode(1280, 720, 30, "YUY2")
        };

        var picked = CameraCaptureMode.AutoPick(modes);
        Assert.Equal("1080p · 30 fps", picked.DisplayLabel);
    }

    [Fact]
    public void ClassifyFriendlyName_MapsCaptureCardAndVirtual_WithoutObsJargonLabels()
    {
        Assert.Equal(CameraDeviceKind.CaptureCard, CameraDeviceClassifier.Classify("Elgato HD60 X"));
        Assert.Equal(CameraDeviceKind.CaptureCard, CameraDeviceClassifier.Classify("AVerMedia Live Gamer Ultra"));
        Assert.Equal(CameraDeviceKind.VirtualCamera, CameraDeviceClassifier.Classify("OBS Virtual Camera"));
        Assert.Equal(CameraDeviceKind.Webcam, CameraDeviceClassifier.Classify("Integrated Camera"));
        Assert.Equal(CameraDeviceKind.Webcam, CameraDeviceClassifier.Classify("HD USB Camera"));
    }
}
