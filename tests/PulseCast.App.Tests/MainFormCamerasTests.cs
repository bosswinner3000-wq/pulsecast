using System.Drawing;
using System.Windows.Forms;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Milestone 3.2 UI: camera + mode pickers by plain name in Basic settings.</summary>
public class MainFormCamerasTests
{
    [Fact]
    public void SettingsCard_ExposesCameraAndModePickers_WithHonesty()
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

                var cameraBox = form.Controls.Find("cameraDeviceComboBox", true).FirstOrDefault() as ComboBox;
                var modeBox = form.Controls.Find("cameraModeComboBox", true).FirstOrDefault() as ComboBox;
                var honesty = form.Controls.Find("cameraHonestyLabel", true).FirstOrDefault() as Label;
                Assert.NotNull(cameraBox);
                Assert.NotNull(modeBox);
                Assert.NotNull(honesty);
                Assert.True(cameraBox!.Items.Count >= 1);
                Assert.True(modeBox!.Items.Count >= 1);
                Assert.False(string.IsNullOrWhiteSpace(honesty!.Text));
                Assert.DoesNotContain("\\\\?\\", honesty.Text, StringComparison.Ordinal);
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
        Assert.True(done.Wait(TimeSpan.FromSeconds(30)), "STA camera picker test timed out.");
        if (threadFault is not null)
        {
            throw threadFault;
        }
    }
}
