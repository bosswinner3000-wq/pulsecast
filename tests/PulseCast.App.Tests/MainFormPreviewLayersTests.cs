using System.Drawing;
using System.Windows.Forms;
using PulseCast.App.Capture;
using PulseCast.App.UI;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Milestone 2.2 UI: short layer list + light inspector; no Studio Mode.</summary>
[Collection("PulseCastConfigFile")]
public class MainFormPreviewLayersTests
{
    [Fact]
    public void LayersCard_ExposesShortCatalogAndLightInspector()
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

                var layersCard = form.Controls.Find("layersCard", true).FirstOrDefault();
                Assert.NotNull(layersCard);

                var addBox = form.Controls.Find("addLayerComboBox", true).FirstOrDefault() as ComboBox;
                Assert.NotNull(addBox);
                Assert.Equal(SourceCatalog.Addable.Count, addBox!.Items.Count);
                Assert.DoesNotContain(
                    addBox.Items.Cast<object>().Select(o => o.ToString() ?? string.Empty),
                    s => s.Contains("studio", StringComparison.OrdinalIgnoreCase));

                Assert.NotNull(form.Controls.Find("layerOpacityTrackBar", true).FirstOrDefault());
                Assert.NotNull(form.Controls.Find("layerCropLeft", true).FirstOrDefault());
                Assert.NotNull(form.Controls.Find("layerListBox", true).FirstOrDefault());

                var honesty = form.Controls.Find("layerHonestyLabel", true).FirstOrDefault() as Label;
                Assert.NotNull(honesty);
                Assert.Contains("Studio", honesty!.Text, StringComparison.OrdinalIgnoreCase);

                var availability = form.Controls.Find("previewAvailabilityLabel", true).FirstOrDefault() as Label;
                Assert.NotNull(availability);
                Assert.Contains("what goes live", availability!.Text, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("WYSIWYG", availability.Text, StringComparison.OrdinalIgnoreCase);
                Assert.NotNull(form.Controls.Find("layersTitleLabel", true).FirstOrDefault());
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
        Assert.True(done.Wait(TimeSpan.FromSeconds(30)), "STA layers UI test timed out.");
        if (threadFault is not null)
        {
            throw threadFault;
        }
    }

    [Fact]
    public void AddCameraLayer_SelectsStubAndUpdatesHonesty()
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

                var addBox = form.Controls.Find("addLayerComboBox", true).FirstOrDefault() as ComboBox;
                var addButton = form.Controls.Find("addLayerButton", true).FirstOrDefault() as Button;
                Assert.NotNull(addBox);
                Assert.NotNull(addButton);

                addBox!.SelectedIndex = 0;
                addButton!.PerformClick();
                Application.DoEvents();

                var list = form.Controls.Find("layerListBox", true).FirstOrDefault() as ListBox;
                Assert.NotNull(list);
                Assert.Single(list!.Items);

                var honesty = form.Controls.Find("layerHonestyLabel", true).FirstOrDefault() as Label;
                Assert.NotNull(honesty);
                Assert.True(
                    honesty!.Text.Contains("plug in", StringComparison.OrdinalIgnoreCase)
                    || honesty.Text.Contains("UVC", StringComparison.OrdinalIgnoreCase)
                    || honesty.Text.Contains("camera", StringComparison.OrdinalIgnoreCase),
                    "Camera honesty should mention plug-in, UVC, or a device name.");

                var surface = form.Controls.Find("honestPreviewSurface", true).FirstOrDefault() as HonestPreviewSurface;
                Assert.NotNull(surface);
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
        Assert.True(done.Wait(TimeSpan.FromSeconds(30)), "STA add-camera test timed out.");
        if (threadFault is not null)
        {
            throw threadFault;
        }
    }
}
