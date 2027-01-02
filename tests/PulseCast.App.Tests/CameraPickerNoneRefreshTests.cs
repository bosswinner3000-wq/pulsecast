using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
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

    [Fact]
    public void CameraPicker_KeepsNoneSelected_AcrossHotPlugRefresh()
    {
        RunSta(() =>
        {
            var enumerator = SimulatedCameraDeviceEnumerator.CreateDemo();
            var watcher = new SimulatedCameraHotPlugWatcher();
            var hub = new CameraDeviceHub(enumerator, watcher);
            var service = new StreamService(
                info => new Process { StartInfo = info, EnableRaisingEvents = true },
                hub);
            using var form = ShowForm(service);

            var cameraBox = form.Controls.Find("cameraDeviceComboBox", true).FirstOrDefault() as ComboBox;
            var layoutBox = form.Controls.Find("layoutComboBox", true).FirstOrDefault() as ComboBox;
            Assert.NotNull(cameraBox);
            Assert.NotNull(layoutBox);

            layoutBox!.SelectedIndex = 2;
            Application.DoEvents();
            cameraBox!.SelectedIndex = 0;
            Application.DoEvents();
            Assert.Contains("(none", cameraBox.SelectedItem?.ToString() ?? string.Empty, StringComparison.OrdinalIgnoreCase);

            var camera = Assert.Single(service.Layers.Layers, l => l.Kind == PreviewLayerKind.CameraStub);
            Assert.False(camera.IsBoundToDevice);

            watcher.NotifyDevicesChanged();
            Application.DoEvents();

            Assert.Equal(0, cameraBox.SelectedIndex);
            Assert.Contains("(none", cameraBox.SelectedItem?.ToString() ?? string.Empty, StringComparison.OrdinalIgnoreCase);
            Assert.False(camera.IsBoundToDevice);
            Assert.True(service.Layouts.CameraExplicitlyUnbound);
        });
    }

    private static MainForm ShowForm(StreamService service)
    {
        Application.EnableVisualStyles();
        var form = new MainForm(service);
        form.SuppressFirstRunGuide = true;
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new Point(-4000, -4000);
        form.Show();
        form.PerformLayout();
        Application.DoEvents();
        return form;
    }

    private static void RunSta(Action body)
    {
        Exception? threadFault = null;
        var done = new ManualResetEventSlim(false);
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
        Assert.True(done.Wait(TimeSpan.FromSeconds(30)), "STA (none) picker refresh test timed out.");
        if (threadFault is not null)
        {
            throw threadFault;
        }
    }
}
