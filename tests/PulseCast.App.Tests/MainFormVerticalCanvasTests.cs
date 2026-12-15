using System.Drawing;
using System.Windows.Forms;
using PulseCast.App.UI;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Milestone 2.3 UI: Vertical toggle beside the large preview; no Studio Mode.</summary>
public class MainFormVerticalCanvasTests
{
    [Fact]
    public void PreviewHeader_ExposesVerticalToggleBesidePreview()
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

                var toggle = form.Controls.Find("verticalCanvasToggle", true).FirstOrDefault() as CheckBox;
                Assert.NotNull(toggle);
                Assert.False(toggle!.Checked);
                Assert.Contains("Vertical", toggle.Text, StringComparison.OrdinalIgnoreCase);

                var surface = form.Controls.Find("honestPreviewSurface", true).FirstOrDefault() as HonestPreviewSurface;
                Assert.NotNull(surface);
                Assert.False(surface!.ShowsVerticalCanvas);

                // Milestone 5.3: studio mode exists in Advanced but stays off and is not default window chrome.
                var studio = form.Controls.Find("studioModeToggle", true).FirstOrDefault() as CheckBox;
                Assert.NotNull(studio);
                Assert.False(studio!.Checked);
                var availability = form.Controls.Find("previewAvailabilityLabel", true).FirstOrDefault() as Label;
                Assert.NotNull(availability);
                Assert.DoesNotContain("studio", availability!.Text, StringComparison.OrdinalIgnoreCase);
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
        Assert.True(done.Wait(TimeSpan.FromSeconds(30)), "STA vertical toggle test timed out.");
        if (threadFault is not null)
        {
            throw threadFault;
        }
    }

    [Fact]
    public void EnablingVertical_ShowsPortraitPreviewMode()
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

                var toggle = form.Controls.Find("verticalCanvasToggle", true).FirstOrDefault() as CheckBox;
                Assert.NotNull(toggle);
                toggle!.Checked = true;
                Application.DoEvents();

                var surface = form.Controls.Find("honestPreviewSurface", true).FirstOrDefault() as HonestPreviewSurface;
                Assert.NotNull(surface);
                Assert.True(surface!.ShowsVerticalCanvas);

                var honesty = form.Controls.Find("verticalCanvasHonestyLabel", true).FirstOrDefault() as Label;
                Assert.NotNull(honesty);
                Assert.Contains("5.2", honesty!.Text, StringComparison.Ordinal);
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
        Assert.True(done.Wait(TimeSpan.FromSeconds(30)), "STA vertical enable test timed out.");
        if (threadFault is not null)
        {
            throw threadFault;
        }
    }
}
