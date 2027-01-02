using System.Drawing;
using System.Windows.Forms;
using PulseCast.App.Capture;
using PulseCast.App.UI;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Milestone 2.3 UI: Vertical toggle beside the large preview; no Studio Mode.</summary>
[Collection("PulseCastConfigFile")]
public class MainFormVerticalCanvasTests
{
    [Fact]
    public void PreviewHeader_ExposesVerticalToggleBesidePreview()
    {
        RunSta(() =>
        {
            using var form = ShowForm();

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
            Assert.Contains("what goes live", availability.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("WYSIWYG", availability.Text, StringComparison.OrdinalIgnoreCase);

            var start = form.Controls.Find("startStreamButton", true).FirstOrDefault() as Button;
            Assert.NotNull(start);
            Assert.Equal("Go live", start!.Text);
            Assert.NotNull(form.Controls.Find("healthStatusLabel", true).FirstOrDefault());
        });
    }

    [Fact]
    public void EnablingVertical_ShowsPortraitPreviewMode()
    {
        RunSta(() =>
        {
            using var form = ShowForm();

            var toggle = form.Controls.Find("verticalCanvasToggle", true).FirstOrDefault() as CheckBox;
            Assert.NotNull(toggle);
            toggle!.Checked = true;
            Application.DoEvents();

            var surface = form.Controls.Find("honestPreviewSurface", true).FirstOrDefault() as HonestPreviewSurface;
            Assert.NotNull(surface);
            Assert.True(surface!.ShowsVerticalCanvas);

            var honesty = form.Controls.Find("verticalCanvasHonestyLabel", true).FirstOrDefault() as Label;
            Assert.NotNull(honesty);
            Assert.True(honesty!.Visible);
            Assert.Contains("Also send to", honesty.Text, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("Record to this PC", honesty.Text, StringComparison.Ordinal);
            Assert.Contains("pending", honesty.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("PulseCast Dev", honesty.Text, StringComparison.Ordinal);
            Assert.DoesNotContain("preview only", honesty.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("not wired yet", honesty.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("preview/record", honesty.Text, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("portrait", toggle.AccessibleDescription, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("beside the large preview", toggle.AccessibleDescription, StringComparison.OrdinalIgnoreCase);

            toggle.Checked = false;
            Application.DoEvents();
            Assert.False(surface.ShowsVerticalCanvas);
            Assert.False(honesty.Visible);
        });
    }

    [Fact]
    public void VerticalSurface_IdlePortraitFramingUsesNineBySixteen()
    {
        RunSta(() =>
        {
            var slot = new PreviewFrameSlot();
            var verticalSlot = new PreviewFrameSlot();
            var layers = new PreviewLayerGraph();
            var vertical = new VerticalCanvas();
            using var surface = new HonestPreviewSurface(slot, layers, vertical, verticalSlot)
            {
                Size = new Size(640, 360)
            };
            surface.CreateControl();
            verticalSlot.Publish(new byte[8 * 16 * 4], 8, 16);
            Assert.True(verticalSlot.TryGetLatest(out _, out _, out _));

            surface.SetShowVertical(true);
            Assert.False(verticalSlot.TryGetLatest(out _, out _, out _));
            Assert.False(verticalSlot.IsPrivacyCoverVisible);

            Assert.True(surface.ShowsVerticalCanvas);
            Assert.True(vertical.Enabled);
            Assert.Contains("Portrait", HonestPreviewSurface.IdleVerticalStatusText, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(1080, vertical.Width);
            Assert.Equal(1920, vertical.Height);
        });
    }

    [Fact]
    public void VerticalToggle_WhilePrivacyOff_KeepsPortraitPrivacyCover()
    {
        RunSta(() =>
        {
            var slot = new PreviewFrameSlot();
            var verticalSlot = new PreviewFrameSlot();
            var layers = new PreviewLayerGraph();
            var vertical = new VerticalCanvas();
            using var surface = new HonestPreviewSurface(slot, layers, vertical, verticalSlot)
            {
                Size = new Size(640, 360)
            };
            surface.CreateControl();

            slot.Publish(new byte[16 * 9 * 4], 16, 9);
            verticalSlot.Publish(new byte[9 * 16 * 4], 9, 16);
            slot.ShowPrivacyCover();
            verticalSlot.ShowPrivacyCover();

            surface.SetShowVertical(true);
            Application.DoEvents();

            Assert.True(surface.ShowsVerticalCanvas);
            Assert.True(verticalSlot.IsPrivacyCoverVisible);
            Assert.True(surface.IsPrivacyCoverVisible);
            Assert.Equal(HonestPreviewSurface.PrivacyCoverText, surface.StatusText);
            Assert.False(verticalSlot.TryGetLatest(out _, out _, out _));

            surface.SetShowVertical(false);
            surface.SetShowVertical(true);
            Application.DoEvents();

            Assert.True(verticalSlot.IsPrivacyCoverVisible);
            Assert.True(surface.IsPrivacyCoverVisible);
            Assert.Equal(HonestPreviewSurface.PrivacyCoverText, surface.StatusText);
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
        Assert.True(done.Wait(TimeSpan.FromSeconds(30)), "STA vertical canvas test timed out.");
        if (threadFault is not null)
        {
            throw threadFault;
        }
    }
}
