using System.Drawing;
using System.Windows.Forms;
using PulseCast.App.UI;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>
/// Milestone 2.1: preview is the dominant region; controls orbit it and cannot
/// collapse it by default at a normal laptop working area.
/// </summary>
[Collection("PulseCastConfigFile")]
public class MainFormHonestPreviewLayoutTests
{
    [Fact]
    public void PreviewRegion_IsLargerThanWorkspace_AtDefaultLaptopSize()
    {
        Exception? threadFault = null;
        var done = new ManualResetEventSlim(false);

        var thread = new Thread(() =>
        {
            try
            {
                Application.EnableVisualStyles();

                using var form = new MainForm();
                form.SuppressFirstRunGuide = true;
                form.StartPosition = FormStartPosition.Manual;
                form.Location = new Point(-4000, -4000);
                form.WindowState = FormWindowState.Normal;
                form.Size = new Size(1100, 760);
                form.Show();
                form.PerformLayout();
                Application.DoEvents();

                var previewCard = form.Controls.Find("mainPreviewCard", true).FirstOrDefault();
                Assert.NotNull(previewCard);
                var previewSurface = form.Controls.Find("honestPreviewSurface", true).FirstOrDefault();
                Assert.NotNull(previewSurface);

                var workspace = form.Controls.Find("mainWorkspace", true).FirstOrDefault();
                Assert.NotNull(workspace);

                Assert.True(
                    previewCard!.Height > workspace!.Height,
                    $"Preview card must dominate: previewCard={previewCard.Height}, workspace={workspace.Height}");
                Assert.True(
                    previewCard.Height >= (int)(form.ClientSize.Height * 0.40),
                    $"Preview card should claim a large share of the window: previewCard={previewCard.Height}, client={form.ClientSize.Height}");
                Assert.True(
                    previewSurface!.Height > 0 && previewSurface.Height >= workspace.Height / 2,
                    $"Inner preview surface should remain substantial: surface={previewSurface.Height}, workspace={workspace.Height}");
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
        Assert.True(done.Wait(TimeSpan.FromSeconds(30)), "STA layout test timed out.");
        if (threadFault is not null)
        {
            throw threadFault;
        }
    }

    [Fact]
    public void PrivacyOff_ShowsCoverOnPreviewImmediately()
    {
        Exception? threadFault = null;
        var done = new ManualResetEventSlim(false);

        var thread = new Thread(() =>
        {
            try
            {
                Application.EnableVisualStyles();

                using var form = new MainForm();
                form.SuppressFirstRunGuide = true;
                form.StartPosition = FormStartPosition.Manual;
                form.Location = new Point(-4000, -4000);
                form.Show();
                form.PerformLayout();
                Application.DoEvents();

                var surface = form.Controls.Find("honestPreviewSurface", true).FirstOrDefault() as HonestPreviewSurface;
                Assert.NotNull(surface);
                Assert.False(surface!.IsPrivacyCoverVisible);

                var privacy = form.Controls.Find("privacyOffButton", true).FirstOrDefault() as Button;
                Assert.NotNull(privacy);
                privacy!.PerformClick();
                Application.DoEvents();

                Assert.True(surface.IsPrivacyCoverVisible);
                Assert.Contains("Privacy off", surface.StatusText, StringComparison.OrdinalIgnoreCase);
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
        Assert.True(done.Wait(TimeSpan.FromSeconds(30)), "STA privacy preview test timed out.");
        if (threadFault is not null)
        {
            throw threadFault;
        }
    }

    [Fact]
    public void IdlePreview_DocumentsDeferredCameraHonesty()
    {
        Exception? threadFault = null;
        var done = new ManualResetEventSlim(false);

        var thread = new Thread(() =>
        {
            try
            {
                Application.EnableVisualStyles();

                using var form = new MainForm();
                form.SuppressFirstRunGuide = true;
                form.StartPosition = FormStartPosition.Manual;
                form.Location = new Point(-4000, -4000);
                form.Show();
                form.PerformLayout();
                Application.DoEvents();

                var surface = form.Controls.Find("honestPreviewSurface", true).FirstOrDefault() as HonestPreviewSurface;
                Assert.NotNull(surface);
                Assert.Contains("camera", surface!.StatusText, StringComparison.OrdinalIgnoreCase);
                Assert.True(
                    surface.StatusText.Contains("plain name", StringComparison.OrdinalIgnoreCase)
                    || surface.StatusText.Contains("UVC", StringComparison.OrdinalIgnoreCase)
                    || surface.StatusText.Contains("reports", StringComparison.OrdinalIgnoreCase),
                    "Idle preview must document camera plain-name / reported-mode honesty.");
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
        Assert.True(done.Wait(TimeSpan.FromSeconds(30)), "STA idle honesty test timed out.");
        if (threadFault is not null)
        {
            throw threadFault;
        }
    }

    [Fact]
    public void SessionStartStop_RemainReachable_At1100x760_And880x640()
    {
        Exception? threadFault = null;
        var done = new ManualResetEventSlim(false);

        var thread = new Thread(() =>
        {
            try
            {
                Application.EnableVisualStyles();
                foreach (var size in new[] { new Size(1100, 760), new Size(880, 640) })
                {
                    using var form = new MainForm();
                    form.SuppressFirstRunGuide = true;
                    form.StartPosition = FormStartPosition.Manual;
                    form.Location = new Point(-4000, -4000);
                    form.WindowState = FormWindowState.Normal;
                    form.Size = size;
                    form.Show();
                    form.PerformLayout();
                    Application.DoEvents();
                    Application.DoEvents();

                    var card = form.Controls.Find("sessionCard", true).FirstOrDefault() as Panel;
                    Assert.NotNull(card);
                    Assert.True(card!.AutoScroll, $"Session card must scroll at {size.Width}x{size.Height}.");

                    var start = form.Controls.Find("startStreamButton", true).FirstOrDefault() as Button;
                    var stop = form.Controls.Find("stopStreamButton", true).FirstOrDefault() as Button;
                    Assert.NotNull(start);
                    Assert.NotNull(stop);

                    AssertButtonInCard(card, start!, size);
                    AssertButtonInCard(card, stop!, size);
                }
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
        Assert.True(done.Wait(TimeSpan.FromSeconds(60)), "STA session layout test timed out.");
        if (threadFault is not null)
        {
            throw threadFault;
        }
    }

    private static void AssertButtonInCard(Panel card, Button button, Size window)
    {
        var bounds = card.RectangleToClient(button.RectangleToScreen(button.ClientRectangle));
        Assert.True(
            bounds.Top >= 0 && bounds.Bottom <= card.ClientSize.Height && bounds.Width > 0 && bounds.Height > 0,
            $"Start/Stop clipped at {window.Width}x{window.Height}: button={button.Name} bounds={bounds} client={card.ClientSize}");
    }
}
