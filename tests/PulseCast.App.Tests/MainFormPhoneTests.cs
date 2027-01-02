using System.Drawing;
using System.Windows.Forms;
using PulseCast.App.Capture;
using PulseCast.App.Capture.Camera;
using PulseCast.App.Services;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Milestone 3.3 UI: Use my phone next to Your camera in Basic settings.</summary>
[Collection("PulseCastConfigFile")]
public class MainFormPhoneTests
{
    [Fact]
    public void SettingsCard_ExposesUseMyPhone_NextToCamera()
    {
        RunSta(() =>
        {
            using var form = ShowForm();

            var usePhone = form.Controls.Find("useMyPhoneButton", true).FirstOrDefault() as Button;
            var pairing = form.Controls.Find("phonePairingLabel", true).FirstOrDefault() as Label;
            var cameraBox = form.Controls.Find("cameraDeviceComboBox", true).FirstOrDefault() as ComboBox;

            Assert.NotNull(usePhone);
            Assert.Equal("Use my phone", usePhone!.Text);
            Assert.NotNull(pairing);
            Assert.NotNull(cameraBox);
            Assert.False(string.IsNullOrWhiteSpace(pairing!.Text));
            Assert.Contains("phone", pairing.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("deferred", pairing.Text, StringComparison.OrdinalIgnoreCase);
            AssertHonestPairingCopy(usePhone!.AccessibleDescription);
            AssertHonestPairingCopy(pairing.Text);
        });
    }

    [Fact]
    public void UseMyPhone_StartsAndStopsBrowserPairing_WhenNoPhoneIsListed()
    {
        RunSta(() =>
        {
            using var form = ShowForm();
            var dir = Directory.CreateTempSubdirectory("pulsecast-phone-").FullName;
            var host = form.SessionService.PhoneCamera = new PulseCast.App.Capture.Phone.PhoneCameraHost(
                form.SessionService.PhoneCamera.Feed,
                form.SessionService.Cameras,
                new PulseCast.App.Capture.Phone.LocalHttpsCertificate(dir),
                () => System.Net.IPAddress.Loopback,
                port: 0);
            var usePhone = form.Controls.Find("useMyPhoneButton", true).FirstOrDefault() as Button;
            var pairing = form.Controls.Find("phonePairingLabel", true).FirstOrDefault() as Label;
            Assert.NotNull(usePhone);
            Assert.NotNull(pairing);

            usePhone!.PerformClick();
            Application.DoEvents();

            Assert.True(host.IsRunning);
            Assert.Contains("https://127.0.0.1:", pairing!.Text, StringComparison.Ordinal);
            Assert.Contains(host.Pairing!.PairingCode, pairing.Text, StringComparison.Ordinal);
            Assert.Equal("Stop phone camera", usePhone.Text);
            var qr = Assert.Single(form.OwnedForms, f => f.Name == "phoneQrForm");
            Assert.NotNull(((PictureBox)qr.Controls.Find("phoneQrImage", true)[0]).Image);
            Assert.DoesNotContain(
                form.SessionService.Layers.Layers,
                l => l.Kind == PreviewLayerKind.PhoneStub && l.HasLiveCapture);

            usePhone.PerformClick();
            Application.DoEvents();
            Assert.False(host.IsRunning);
            Assert.Equal("Use my phone", usePhone.Text);
            Assert.True(qr.IsDisposed);
            AssertHonestPairingCopy(pairing.Text);
            Directory.Delete(dir, recursive: true);
        });
    }

    [Fact]
    public void CameraNone_ThenWebcam_ThenDeviceRefresh_DoesNotRebindUnboundPhone()
    {
        RunSta(() =>
        {
            var enumerator = SimulatedCameraDeviceEnumerator.CreateDemo();
            var watcher = new SimulatedCameraHotPlugWatcher();
            var hub = new CameraDeviceHub(enumerator, watcher);
            var service = new StreamService(
                info => throw new InvalidOperationException("Phone unbind test must not launch FFmpeg."),
                hub);
            using var form = ShowForm(service);

            var addBox = form.Controls.Find("addLayerComboBox", true).FirstOrDefault() as ComboBox;
            var addButton = form.Controls.Find("addLayerButton", true).FirstOrDefault() as Button;
            var cameraBox = form.Controls.Find("cameraDeviceComboBox", true).FirstOrDefault() as ComboBox;
            Assert.NotNull(addBox);
            Assert.NotNull(addButton);
            Assert.NotNull(cameraBox);

            SelectSource(addBox!, "Your phone");
            addButton!.PerformClick();
            Application.DoEvents();
            var phone = Assert.Single(form.SessionService.Layers.Layers, l => l.Kind == PreviewLayerKind.PhoneStub);
            Assert.True(phone.IsBoundToDevice);

            cameraBox!.SelectedIndex = 0;
            Application.DoEvents();
            Assert.False(phone.IsBoundToDevice);

            var webcamIndex = IndexOfDevice(cameraBox, "Logitech C920");
            Assert.True(webcamIndex > 0);
            cameraBox.SelectedIndex = webcamIndex;
            Application.DoEvents();
            Assert.False(phone.IsBoundToDevice);

            hub.Refresh();
            Application.DoEvents();
            Assert.False(phone.IsBoundToDevice);
            Assert.Equal("Your phone", phone.DisplayName);
        });
    }

    [Fact]
    public void HotPlug_UnbindsPhoneLayer_WhenBoundPhoneDisappears()
    {
        RunSta(() =>
        {
            var enumerator = SimulatedCameraDeviceEnumerator.CreateDemo();
            var watcher = new SimulatedCameraHotPlugWatcher();
            var hub = new CameraDeviceHub(enumerator, watcher);
            var service = new StreamService(
                info => throw new InvalidOperationException("Phone hot-plug test must not launch FFmpeg."),
                hub);
            using var form = ShowForm(service);

            var addBox = form.Controls.Find("addLayerComboBox", true).FirstOrDefault() as ComboBox;
            var addButton = form.Controls.Find("addLayerButton", true).FirstOrDefault() as Button;
            Assert.NotNull(addBox);
            Assert.NotNull(addButton);

            SelectSource(addBox!, "Your phone");
            addButton!.PerformClick();
            Application.DoEvents();
            var phone = Assert.Single(form.SessionService.Layers.Layers, l => l.Kind == PreviewLayerKind.PhoneStub);
            Assert.True(phone.IsBoundToDevice);

            enumerator.Remove("sim-phone-pixel-uvc");
            watcher.NotifyDevicesChanged();
            Application.DoEvents();

            Assert.False(phone.IsBoundToDevice);
            Assert.Equal("Your phone", phone.DisplayName);
        });
    }

    private static MainForm ShowForm(StreamService? service = null)
    {
        Application.EnableVisualStyles();
        var form = service is null ? new MainForm() : new MainForm(service);
        form.SuppressFirstRunGuide = true;
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new Point(-4000, -4000);
        form.Show();
        form.PerformLayout();
        Application.DoEvents();
        return form;
    }

    private static void AssertHonestPairingCopy(string? text)
    {
        Assert.False(string.IsNullOrWhiteSpace(text));
        Assert.DoesNotContain("scan QR", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("8787", text, StringComparison.Ordinal);
        Assert.DoesNotContain("/phone?code=", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("https://", text, StringComparison.OrdinalIgnoreCase);
    }

    private static void SelectSource(ComboBox addBox, string displayName)
    {
        for (var i = 0; i < addBox.Items.Count; i++)
        {
            if (string.Equals(addBox.Items[i]?.ToString(), displayName, StringComparison.Ordinal))
            {
                addBox.SelectedIndex = i;
                return;
            }
        }

        throw new InvalidOperationException("Source not found: " + displayName);
    }

    private static int IndexOfDevice(ComboBox cameraBox, string plainName)
    {
        for (var i = 0; i < cameraBox.Items.Count; i++)
        {
            if (cameraBox.Items[i]?.ToString()?.Contains(plainName, StringComparison.Ordinal) == true)
            {
                return i;
            }
        }

        return -1;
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
        Assert.True(done.Wait(TimeSpan.FromSeconds(30)), "STA Use my phone test timed out.");
        if (threadFault is not null)
        {
            throw threadFault;
        }
    }
}
