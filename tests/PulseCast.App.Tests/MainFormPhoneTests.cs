using System.Drawing;
using System.Windows.Forms;
using PulseCast.App.Capture;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Milestone 3.3 UI: Use my phone next to Your camera in Basic settings.</summary>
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
        });
    }

    [Fact]
    public void UseMyPhone_ShowsPairingHonesty_WhenNoPhoneIsListed()
    {
        RunSta(() =>
        {
            using var form = ShowForm();
            var usePhone = form.Controls.Find("useMyPhoneButton", true).FirstOrDefault() as Button;
            var pairing = form.Controls.Find("phonePairingLabel", true).FirstOrDefault() as Label;
            Assert.NotNull(usePhone);
            Assert.NotNull(pairing);

            usePhone!.PerformClick();
            Application.DoEvents();

            Assert.Contains("Code ", pairing!.Text, StringComparison.Ordinal);
            Assert.Contains("partial", pairing.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Your phone is ready", pairing.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(
                form.SessionService.Layers.Layers,
                l => l.Kind == PreviewLayerKind.PhoneStub && l.HasLiveCapture);
        });
    }

    private static MainForm ShowForm()
    {
        Application.EnableVisualStyles();
        var form = new MainForm();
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
        Assert.True(done.Wait(TimeSpan.FromSeconds(30)), "STA Use my phone test timed out.");
        if (threadFault is not null)
        {
            throw threadFault;
        }
    }
}
