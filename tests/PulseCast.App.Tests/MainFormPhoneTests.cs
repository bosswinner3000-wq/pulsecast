using System.Drawing;
using System.Windows.Forms;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Milestone 3.3 UI: Use my phone next to Your camera in Basic settings.</summary>
public class MainFormPhoneTests
{
    [Fact]
    public void SettingsCard_ExposesUseMyPhone_NextToCamera()
    {
        Exception? threadFault = null;
        var done = new ManualResetEventSlim(false);

        var thread = new Thread(() =>
        {
            try
            {
                Application.EnableVisualStyles();

                using var form = new MainForm();
                form.StartPosition = FormStartPosition.Manual;
                form.Location = new Point(-4000, -4000);
                form.Show();
                form.PerformLayout();
                Application.DoEvents();

                var usePhone = form.Controls.Find("useMyPhoneButton", true).FirstOrDefault() as Button;
                var pairing = form.Controls.Find("phonePairingLabel", true).FirstOrDefault() as Label;
                var cameraBox = form.Controls.Find("cameraDeviceComboBox", true).FirstOrDefault() as ComboBox;

                Assert.NotNull(usePhone);
                Assert.Equal("Use my phone", usePhone!.Text);
                Assert.NotNull(pairing);
                Assert.NotNull(cameraBox);
                Assert.False(string.IsNullOrWhiteSpace(pairing!.Text));
                Assert.Contains("phone", pairing.Text, StringComparison.OrdinalIgnoreCase);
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

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(done.Wait(TimeSpan.FromSeconds(30)), "STA Use my phone test timed out.");
        if (threadFault is not null)
        {
            throw threadFault;
        }
    }
}
