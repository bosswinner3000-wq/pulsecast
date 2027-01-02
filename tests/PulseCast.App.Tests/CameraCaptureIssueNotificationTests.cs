using PulseCast.App.Capture;
using PulseCast.App.Capture.Camera;
using Xunit;

namespace PulseCast.App.Tests;

public class CameraCaptureIssueNotificationTests
{
    private static PreviewLayer BoundCamera()
    {
        var graph = new PreviewLayerGraph();
        var camera = graph.AddFromCatalog(PreviewLayerKind.CameraStub);
        var device = new CameraDeviceInfo(
            "sim-small-cam",
            "Acme UVC",
            CameraDeviceKind.Webcam,
            IsUvcClassCompliant: true,
            Modes: new[] { new CameraCaptureMode(8, 8, 30, "YUY2") },
            VendorHonestyNote: string.Empty);
        CameraLayerBinder.Bind(camera, device, device.Modes[0]);
        return camera;
    }

    [Fact]
    public void CaptureIssue_NotifiesAndUpdatesHonesty()
    {
        var camera = BoundCamera();
        Assert.DoesNotContain("disconnected", camera.HonestyNote, StringComparison.OrdinalIgnoreCase);
        var notifications = 0;
        camera.CaptureIssueChanged += () => notifications++;

        camera.SetCaptureIssue("Camera disconnected. Reconnect it or choose another camera.");

        Assert.Equal(1, notifications);
        Assert.Contains("disconnected", camera.HonestyNote, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void FirstLiveFrame_NotifiesOnce_WhenPlaceholderHasNoIssue()
    {
        var camera = BoundCamera();
        Assert.Contains(PreviewLayer.PreviewCaptureInactiveHonesty, camera.HonestyNote, StringComparison.OrdinalIgnoreCase);
        var notifications = 0;
        camera.CaptureIssueChanged += () => notifications++;

        camera.SetSolidSource(8, 8, 11, 22, 33);

        Assert.Equal(1, notifications);
        Assert.DoesNotContain(PreviewLayer.PreviewCaptureInactiveHonesty, camera.HonestyNote, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("placeholder", camera.HonestyNote, StringComparison.OrdinalIgnoreCase);

        camera.SetSolidSource(8, 8, 12, 23, 34);
        Assert.Equal(1, notifications);
    }
}
