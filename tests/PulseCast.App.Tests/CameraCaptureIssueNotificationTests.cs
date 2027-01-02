using System.Windows.Forms;
using PulseCast.App.Capture;
using PulseCast.App.Capture.Camera;
using PulseCast.App.UI;
using Xunit;

namespace PulseCast.App.Tests;

public class CameraCaptureIssueNotificationTests
{
    [Fact]
    public void Inspector_RefreshesHonestyLabel_WhenCaptureIssueChanges()
    {
        RunSta(() =>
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
            using var panel = new LayerInspectorPanel(graph);
            var label = FindControl<Label>(panel, "layerHonestyLabel");
            Assert.DoesNotContain("disconnected", label.Text, StringComparison.OrdinalIgnoreCase);
            var notifications = 0;
            camera.CaptureIssueChanged += () => notifications++;

            camera.SetCaptureIssue("Camera disconnected. Reconnect it or choose another camera.");

            Assert.Equal(1, notifications);
            Assert.Contains("disconnected", label.Text, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Fact]
    public void FirstLiveFrame_NotifiesInspector_WhenPlaceholderHasNoIssue()
    {
        RunSta(() =>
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
            using var panel = new LayerInspectorPanel(graph);
            var label = FindControl<Label>(panel, "layerHonestyLabel");
            Assert.Contains(PreviewLayer.PreviewCaptureInactiveHonesty, label.Text, StringComparison.OrdinalIgnoreCase);
            var notifications = 0;
            camera.CaptureIssueChanged += () => notifications++;

            camera.SetSolidSource(8, 8, 11, 22, 33);

            Assert.Equal(1, notifications);
            Assert.DoesNotContain(PreviewLayer.PreviewCaptureInactiveHonesty, label.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("placeholder", label.Text, StringComparison.OrdinalIgnoreCase);

            camera.SetSolidSource(8, 8, 12, 23, 34);
            Assert.Equal(1, notifications);
        });
    }

    private static T FindControl<T>(Control parent, string name) where T : Control
    {
        foreach (Control child in parent.Controls)
        {
            if (child is T match && child.Name == name)
            {
                return match;
            }

            if (child.HasChildren)
            {
                var nested = FindControlOrDefault<T>(child, name);
                if (nested is not null)
                {
                    return nested;
                }
            }
        }

        throw new InvalidOperationException($"Control {name} was not found.");
    }

    private static T? FindControlOrDefault<T>(Control parent, string name) where T : Control
    {
        foreach (Control child in parent.Controls)
        {
            if (child is T match && child.Name == name)
            {
                return match;
            }

            if (child.HasChildren)
            {
                var nested = FindControlOrDefault<T>(child, name);
                if (nested is not null)
                {
                    return nested;
                }
            }
        }

        return null;
    }

    private static void RunSta(Action body)
    {
        Exception? threadFault = null;
        using var done = new ManualResetEventSlim(false);
        var thread = new Thread(() =>
        {
            try
            {
                body();
            }
            catch (Exception ex)
            {
                threadFault = ex;
            }
            finally
            {
                done.Set();
            }
        });
        thread.IsBackground = true;
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(done.Wait(TimeSpan.FromSeconds(10)), "STA capture issue notification test timed out.");
        Assert.True(threadFault is null, threadFault?.ToString());
    }
}
