using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using PulseCast.App.Capture;
using PulseCast.App.Capture.Camera;
using PulseCast.App.Services;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Milestone 3.2 review: chosen camera mode survives layout apply and device-list refresh.</summary>
[Collection("PulseCastConfigFile")]
public class CameraModePersistenceTests
{
    [Fact]
    public void LayoutApply_KeepsRememberedMode_WhenDeviceStillReportsIt()
    {
        var enumerator = SimulatedCameraDeviceEnumerator.CreateDemo();
        using var hub = new CameraDeviceHub(enumerator, new SimulatedCameraHotPlugWatcher());
        var graph = new PreviewLayerGraph();
        var session = new LayoutSession(graph, hub);
        session.Apply(NamedLayoutKind.Camera);

        var camera = Assert.Single(graph.Layers, l => l.Kind == PreviewLayerKind.CameraStub);
        var device = hub.OfKind(CameraDeviceKind.Webcam).Single();
        var chosen = device.Modes.Single(m => m.Width == 1280 && m.Height == 720);
        session.PreferredWebcamId = device.Id;
        session.RememberCameraMode(device.Id, chosen.DisplayLabel);
        CameraLayerBinder.BindListedDevice(camera, device, chosen);

        session.Apply(NamedLayoutKind.ScreenAndCamera);
        session.Apply(NamedLayoutKind.Camera);

        Assert.Equal(chosen.DisplayLabel, camera.BoundModeLabel);
        Assert.Equal(device.Id, camera.BoundDeviceId);
    }

    [Fact]
    public void HotPlugRefresh_KeepsRememberedMode_OnLayoutRebind()
    {
        var enumerator = SimulatedCameraDeviceEnumerator.CreateDemo();
        var watcher = new SimulatedCameraHotPlugWatcher();
        using var hub = new CameraDeviceHub(enumerator, watcher);
        var graph = new PreviewLayerGraph();
        var session = new LayoutSession(graph, hub);
        session.Apply(NamedLayoutKind.Camera);

        var camera = Assert.Single(graph.Layers, l => l.Kind == PreviewLayerKind.CameraStub);
        var device = hub.OfKind(CameraDeviceKind.Webcam).Single();
        var chosen = device.Modes.Single(m => m.FramesPerSecond == 30 && m.Width == 640);
        session.PreferredWebcamId = device.Id;
        session.RememberCameraMode(device.Id, chosen.DisplayLabel);
        CameraLayerBinder.BindListedDevice(camera, device, chosen);

        watcher.NotifyDevicesChanged();

        Assert.Equal(chosen.DisplayLabel, camera.BoundModeLabel);
        Assert.Equal("Logitech C920", camera.DisplayName);
    }

    [Fact]
    public void ModePicker_KeepsChosenMode_AcrossLayoutSwitchAndDeviceRefresh()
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
            var modeBox = form.Controls.Find("cameraModeComboBox", true).FirstOrDefault() as ComboBox;
            var layoutBox = form.Controls.Find("layoutComboBox", true).FirstOrDefault() as ComboBox;
            Assert.NotNull(cameraBox);
            Assert.NotNull(modeBox);
            Assert.NotNull(layoutBox);

            cameraBox!.SelectedIndex = 1;
            Application.DoEvents();
            var chosenIndex = FindModeIndex(modeBox!, "720p · 30 fps");
            Assert.True(chosenIndex >= 0);
            modeBox!.SelectedIndex = chosenIndex;
            Application.DoEvents();
            Assert.Equal("720p · 30 fps", modeBox.SelectedItem?.ToString());

            layoutBox!.SelectedIndex = 1;
            Application.DoEvents();
            layoutBox.SelectedIndex = 2;
            Application.DoEvents();
            Assert.Equal("720p · 30 fps", modeBox.SelectedItem?.ToString());

            watcher.NotifyDevicesChanged();
            Application.DoEvents();
            Assert.Equal("720p · 30 fps", modeBox.SelectedItem?.ToString());
        });
    }

    private static int FindModeIndex(ComboBox modeBox, string label)
    {
        for (var i = 0; i < modeBox.Items.Count; i++)
        {
            if (string.Equals(modeBox.Items[i]?.ToString(), label, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return -1;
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
        Assert.True(done.Wait(TimeSpan.FromSeconds(30)), "STA camera mode persistence test timed out.");
        if (threadFault is not null)
        {
            throw threadFault;
        }
    }
}
