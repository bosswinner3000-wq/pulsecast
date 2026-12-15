using System.Drawing;
using System.Windows.Forms;
using PulseCast.App.Capture;
using PulseCast.App.UI;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Milestone 3.1 UI: named layouts + plain sources; no collection manager.</summary>
public class MainFormLayoutsSourcesTests
{
    [Fact]
    public void PreviewHeader_ExposesNamedLayoutSwitcher_WithoutCollectionManager()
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

                var layoutBox = form.Controls.Find("layoutComboBox", true).FirstOrDefault() as ComboBox;
                Assert.NotNull(layoutBox);
                Assert.Equal(NamedLayoutCatalog.Entries.Count, layoutBox!.Items.Count);
                var labels = layoutBox.Items.Cast<object>().Select(o => o.ToString() ?? string.Empty).ToArray();
                Assert.Contains(labels, s => s.Contains("Screen and camera", StringComparison.OrdinalIgnoreCase));
                Assert.DoesNotContain(labels, s => s.Contains("collection", StringComparison.OrdinalIgnoreCase));
                Assert.DoesNotContain(labels, s => s.Contains("scene collection", StringComparison.OrdinalIgnoreCase));

                var honesty = form.Controls.Find("layoutHonestyLabel", true).FirstOrDefault() as Label;
                Assert.NotNull(honesty);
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
        Assert.True(done.Wait(TimeSpan.FromSeconds(30)), "STA layout switcher test timed out.");
        if (threadFault is not null)
        {
            throw threadFault;
        }
    }

    [Fact]
    public void SourcesCard_UsesPlainAddableNames_AndRearrangeControls()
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

                var addBox = form.Controls.Find("addLayerComboBox", true).FirstOrDefault() as ComboBox;
                Assert.NotNull(addBox);
                Assert.Equal(SourceCatalog.Addable.Count, addBox!.Items.Count);
                var names = addBox.Items.Cast<object>()
                    .Select(o => o.ToString() ?? string.Empty)
                    .ToArray();
                Assert.Contains(names, n => n.Contains("Your camera", StringComparison.OrdinalIgnoreCase));
                Assert.Contains(names, n => n.Contains("Your phone", StringComparison.OrdinalIgnoreCase));
                Assert.Contains(names, n => n.Contains("Capture card", StringComparison.OrdinalIgnoreCase));
                Assert.Contains(names, n => n.Contains("Virtual camera", StringComparison.OrdinalIgnoreCase));
                Assert.DoesNotContain(names, n => n.Contains("Display Capture", StringComparison.OrdinalIgnoreCase));

                Assert.NotNull(form.Controls.Find("moveLayerUpButton", true).FirstOrDefault());
                Assert.NotNull(form.Controls.Find("moveLayerDownButton", true).FirstOrDefault());

                var title = form.Controls.Find("layersTitleLabel", true).FirstOrDefault() as Label;
                Assert.NotNull(title);
                Assert.Contains("SOURCE", title!.Text, StringComparison.OrdinalIgnoreCase);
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
        Assert.True(done.Wait(TimeSpan.FromSeconds(30)), "STA sources card test timed out.");
        if (threadFault is not null)
        {
            throw threadFault;
        }
    }

    [Fact]
    public void SwitchingLayout_AppliesCameraPip_AndShowsDeferredHonesty()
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

                var layoutBox = form.Controls.Find("layoutComboBox", true).FirstOrDefault() as ComboBox;
                Assert.NotNull(layoutBox);

                // Screen and camera is index 1 in NamedLayoutCatalog.
                layoutBox!.SelectedIndex = 1;
                Application.DoEvents();

                var list = form.Controls.Find("layerListBox", true).FirstOrDefault() as ListBox;
                Assert.NotNull(list);
                Assert.True(list!.Items.Count >= 1);

                var honesty = form.Controls.Find("layoutHonestyLabel", true).FirstOrDefault() as Label;
                Assert.NotNull(honesty);
                Assert.True(
                    honesty!.Text.Contains("plug in", StringComparison.OrdinalIgnoreCase)
                    || honesty.Text.Contains("camera", StringComparison.OrdinalIgnoreCase),
                    "Screen-and-camera honesty should mention camera or plug-in.");

                layoutBox.SelectedIndex = 2; // Camera
                Application.DoEvents();
                Assert.True(
                    honesty.Text.Contains("plug in", StringComparison.OrdinalIgnoreCase)
                    || honesty.Text.Contains("Camera", StringComparison.OrdinalIgnoreCase),
                    "Camera layout honesty should mention plug-in or camera name.");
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
        Assert.True(done.Wait(TimeSpan.FromSeconds(30)), "STA layout apply test timed out.");
        if (threadFault is not null)
        {
            throw threadFault;
        }
    }
}
