using System.Drawing;
using System.Windows.Forms;
using PulseCast.App.Capture;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Milestone 3.2 UI: camera + mode pickers by plain name in Basic settings.</summary>
[Collection("PulseCastConfigFile")]
public class MainFormCamerasTests
{
    [Fact]
    public void SettingsCard_ExposesCameraAndModePickers_WithHonesty()
    {
        RunSta(() =>
        {
            using var form = ShowForm();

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
            Assert.True(
                honesty.Text.Contains("placeholder", StringComparison.OrdinalIgnoreCase)
                || honesty.Text.Contains("plug in", StringComparison.OrdinalIgnoreCase)
                || honesty.Text.Contains(PreviewLayer.PreviewCaptureInactiveHonesty, StringComparison.OrdinalIgnoreCase),
                "Camera honesty must stay a placeholder until preview capture is active.");
            Assert.Equal("Camera", cameraBox.AccessibleName);
            Assert.Contains("plain name", cameraBox.AccessibleDescription, StringComparison.OrdinalIgnoreCase);
            Assert.Equal("Camera mode", modeBox.AccessibleName);
            Assert.Contains("reports", modeBox.AccessibleDescription, StringComparison.OrdinalIgnoreCase);

            Assert.NotNull(form.Controls.Find("recordLocallyCheckBox", true).FirstOrDefault());
            Assert.NotNull(form.Controls.Find("destinationComboBox", true).FirstOrDefault());
            Assert.NotNull(form.Controls.Find("saveACopyCheckBox", true).FirstOrDefault());
            Assert.NotNull(form.Controls.Find("verticalCanvasToggle", true).FirstOrDefault());
        });
    }

    [Fact]
    public void CameraLayout_Honesty_MentionsPlugInOrBoundDevice()
    {
        RunSta(() =>
        {
            using var form = ShowForm();
            var layoutBox = form.Controls.Find("layoutComboBox", true).FirstOrDefault() as ComboBox;
            var honesty = form.Controls.Find("layoutHonestyLabel", true).FirstOrDefault() as Label;
            Assert.NotNull(layoutBox);
            Assert.NotNull(honesty);

            layoutBox!.SelectedIndex = 2;
            Application.DoEvents();
            Assert.Equal(NamedLayoutKind.Camera, form.SessionService.Layouts.Current);
            Assert.True(
                honesty!.Text.Contains("plug in", StringComparison.OrdinalIgnoreCase)
                || honesty.Text.Contains("placeholder", StringComparison.OrdinalIgnoreCase)
                || honesty.Text.Contains("Camera", StringComparison.OrdinalIgnoreCase),
                "Camera layout honesty should mention plug-in wait or a placeholder until preview capture is active.");
            Assert.DoesNotContain("deferred", honesty.Text, StringComparison.OrdinalIgnoreCase);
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
        Assert.True(done.Wait(TimeSpan.FromSeconds(30)), "STA camera picker test timed out.");
        if (threadFault is not null)
        {
            throw threadFault;
        }
    }
}
