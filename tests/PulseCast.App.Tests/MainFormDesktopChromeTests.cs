using System.Drawing;
using System.Windows.Forms;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Milestone 5.5 desktop chrome: preview-first shell, grouped rails, live badge.</summary>
[Collection("PulseCastConfigFile")]
public class MainFormDesktopChromeTests
{
    [Fact]
    public void Shell_ExposesGroupedSections_AndLiveBadge_WithAccessibleNames()
    {
        RunSta(() =>
        {
            using var form = CreateForm(new Size(1180, 780));

            Assert.NotNull(form.Controls.Find("mainChromeHeader", true).FirstOrDefault());
            Assert.NotNull(form.Controls.Find("brandTitleLabel", true).FirstOrDefault());
            Assert.Equal("PulseCast", form.Controls.Find("brandTitleLabel", true)[0].Text);

            var badge = Assert.IsType<Label>(form.Controls.Find("sessionBadgeLabel", true)[0]);
            Assert.Equal("Live status", badge.AccessibleName);
            Assert.Equal("Ready", badge.Text);

            Assert.Equal("Output", form.Controls.Find("outputSectionTitle", true)[0].Text);
            Assert.Equal("Sources", form.Controls.Find("layersTitleLabel", true)[0].Text);
            Assert.Equal("Session", form.Controls.Find("sessionSectionTitle", true)[0].Text);
            Assert.Equal("Preview", form.Controls.Find("previewSectionTitle", true)[0].Text);
            Assert.Equal("Layouts", form.Controls.Find("layoutsSectionTitle", true)[0].Text);
            Assert.Equal("Audio", form.Controls.Find("audioSectionTitle", true)[0].Text);
            Assert.Equal("Mixer", form.Controls.Find("audioMixerTitleLabel", true)[0].Text);
            Assert.Equal("Advanced", form.Controls.Find("advancedSectionTitle", true)[0].Text);
            Assert.Equal("Destination", form.Controls.Find("destinationLabel", true)[0].Text);

            var stop = Assert.IsType<Button>(form.Controls.Find("stopStreamButton", true)[0]);
            Assert.Equal("danger", stop.Tag as string);
            Assert.True(stop.MinimumSize.Height >= 40);

            var start = Assert.IsType<Button>(form.Controls.Find("startStreamButton", true)[0]);
            Assert.Equal("primary", start.Tag as string);
            Assert.Equal("Go live", start.AccessibleName);
            Assert.True(start.MinimumSize.Width >= 160);
            Assert.True(start.MinimumSize.Height >= 40);
            Assert.Same(start.Parent, form.Controls.Find("saveACopyCheckBox", true)[0].Parent);

            var previewHint = form.Controls.Find("previewAvailabilityLabel", true)[0];
            Assert.Contains("what goes live", previewHint.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("WYSIWYG", previewHint.Text, StringComparison.OrdinalIgnoreCase);

            var destination = Assert.IsType<ComboBox>(form.Controls.Find("destinationComboBox", true)[0]);
            Assert.Equal(PulseCast.App.UI.AppTheme.Dark.Input, destination.BackColor);
            Assert.Equal(PulseCast.App.UI.AppTheme.Dark.Accent, start.BackColor);
            Assert.Equal(PulseCast.App.UI.AppTheme.Dark.Danger, stop.BackColor);

            var opacity = Assert.IsType<TrackBar>(form.Controls.Find("layerOpacityTrackBar", true)[0]);
            Assert.Equal(PulseCast.App.UI.AppTheme.Dark.Surface, opacity.BackColor);
            var micLevel = Assert.IsType<TrackBar>(form.Controls.Find("micMixerLevelBar", true)[0]);
            Assert.Equal(PulseCast.App.UI.AppTheme.Dark.Surface, micLevel.BackColor);

            var themeButton = Assert.IsType<Button>(form.Controls.Find("themeButton", true)[0]);
            themeButton.PerformClick();
            Application.DoEvents();
            Assert.Equal(PulseCast.App.UI.AppTheme.Light.Input, destination.BackColor);
            Assert.Equal(PulseCast.App.UI.AppTheme.Light.Accent, start.BackColor);
        });
    }

    [Fact]
    public void Preview_StillDominatesWorkspace_AtDefaultLaptopSize()
    {
        RunSta(() =>
        {
            using var form = CreateForm(new Size(1100, 760));
            var previewCard = form.Controls.Find("mainPreviewCard", true).FirstOrDefault();
            var workspace = form.Controls.Find("mainWorkspace", true).FirstOrDefault();
            Assert.NotNull(previewCard);
            Assert.NotNull(workspace);
            Assert.True(
                previewCard!.Height > workspace!.Height,
                $"Preview must dominate: preview={previewCard.Height}, workspace={workspace.Height}");
            Assert.True(
                previewCard.Height >= (int)(form.ClientSize.Height * 0.40),
                $"Preview share too small: preview={previewCard.Height}, client={form.ClientSize.Height}");
        });
    }

    private static MainForm CreateForm(Size size)
    {
        Application.EnableVisualStyles();
        var form = new MainForm
        {
            SuppressFirstRunGuide = true,
            StartPosition = FormStartPosition.Manual,
            Location = new Point(-4000, -4000),
            WindowState = FormWindowState.Normal,
            Size = size
        };
        form.Show();
        form.PerformLayout();
        Application.DoEvents();
        return form;
    }

    private static void RunSta(Action action)
    {
        Exception? threadFault = null;
        var done = new ManualResetEventSlim(false);
        var thread = new Thread(() =>
        {
            try
            {
                action();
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
        Assert.True(done.Wait(TimeSpan.FromSeconds(45)), "STA desktop chrome test timed out.");
        if (threadFault is not null)
        {
            throw threadFault;
        }
    }
}
