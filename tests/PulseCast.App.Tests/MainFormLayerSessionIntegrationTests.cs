using System.Drawing;
using System.Windows.Forms;
using PulseCast.App.Capture;
using PulseCast.App.UI;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>
/// Headless STA checks that M2.2 layers sit beside merged 1.5/1.6/2.1 chrome
/// without needing a live desktop session or first-run dialog.
/// </summary>
[Collection("PulseCastConfigFile")]
public class MainFormLayerSessionIntegrationTests
{
    [Fact]
    public void LayersCard_SitsBesideGoLiveHealthAndPreview()
    {
        RunSta(() =>
        {
            using var form = ShowForm(new Size(1100, 760));

            Assert.NotNull(form.Controls.Find("layersCard", true).FirstOrDefault());
            Assert.NotNull(form.Controls.Find("honestPreviewSurface", true).FirstOrDefault());
            Assert.NotNull(form.Controls.Find("healthStatusLabel", true).FirstOrDefault());
            Assert.NotNull(form.Controls.Find("stepDownVideoQualityButton", true).FirstOrDefault());

            var start = form.Controls.Find("startStreamButton", true).FirstOrDefault() as Button;
            Assert.NotNull(start);
            Assert.Equal("Go live", start!.Text);

            var workspace = form.Controls.Find("mainWorkspace", true).FirstOrDefault() as TableLayoutPanel;
            Assert.NotNull(workspace);
            Assert.Equal(3, workspace!.ColumnCount);

            var previewCard = form.Controls.Find("mainPreviewCard", true).FirstOrDefault();
            Assert.NotNull(previewCard);
            Assert.True(
                previewCard!.Height > workspace.Height,
                $"Preview must stay dominant after layers column: preview={previewCard.Height}, workspace={workspace.Height}");
        });
    }

    [Fact]
    public void Inspector_HideOpacityCropAndRemove_UpdateGraph()
    {
        RunSta(() =>
        {
            using var form = ShowForm(new Size(1100, 760));
            var addBox = form.Controls.Find("addLayerComboBox", true).FirstOrDefault() as ComboBox;
            var addButton = form.Controls.Find("addLayerButton", true).FirstOrDefault() as Button;
            Assert.NotNull(addBox);
            Assert.NotNull(addButton);

            SelectSource(addBox!, "Image");
            addButton!.PerformClick();
            Application.DoEvents();

            var visible = form.Controls.Find("layerVisibleCheckBox", true).FirstOrDefault() as CheckBox;
            var opacity = form.Controls.Find("layerOpacityTrackBar", true).FirstOrDefault() as TrackBar;
            var cropLeft = form.Controls.Find("layerCropLeft", true).FirstOrDefault() as NumericUpDown;
            var list = form.Controls.Find("layerListBox", true).FirstOrDefault() as ListBox;
            Assert.NotNull(visible);
            Assert.NotNull(opacity);
            Assert.NotNull(cropLeft);
            Assert.NotNull(list);
            Assert.Single(list!.Items);

            visible!.Checked = false;
            opacity!.Value = 40;
            cropLeft!.Value = 20;
            Application.DoEvents();

            Assert.Contains("hidden", list.Items[0]!.ToString(), StringComparison.OrdinalIgnoreCase);

            var remove = form.Controls.Find("removeLayerButton", true).FirstOrDefault() as Button;
            Assert.NotNull(remove);
            remove!.PerformClick();
            Application.DoEvents();
            Assert.Empty(list.Items);
        });
    }

    [Fact]
    public void TextLayer_InspectorWritesContent()
    {
        RunSta(() =>
        {
            using var form = ShowForm(new Size(1100, 760));
            var addBox = form.Controls.Find("addLayerComboBox", true).FirstOrDefault() as ComboBox;
            var addButton = form.Controls.Find("addLayerButton", true).FirstOrDefault() as Button;
            SelectSource(addBox!, "Text");
            addButton!.PerformClick();
            Application.DoEvents();

            var textBox = form.Controls.Find("layerTextBox", true).FirstOrDefault() as TextBox;
            Assert.NotNull(textBox);
            Assert.True(textBox!.Enabled);
            textBox.Text = "Stand by";
            Application.DoEvents();
            Assert.Equal("Stand by", textBox.Text);
        });
    }

    [Fact]
    public void PrivacyOff_CoversPreview_WhileLayersCardRemains()
    {
        RunSta(() =>
        {
            using var form = ShowForm(new Size(1100, 760));
            var addButton = form.Controls.Find("addLayerButton", true).FirstOrDefault() as Button;
            addButton!.PerformClick();
            Application.DoEvents();

            var surface = form.Controls.Find("honestPreviewSurface", true).FirstOrDefault() as HonestPreviewSurface;
            var privacy = form.Controls.Find("privacyOffButton", true).FirstOrDefault() as Button;
            Assert.NotNull(surface);
            Assert.NotNull(privacy);
            Assert.False(surface!.IsPrivacyCoverVisible);

            privacy!.PerformClick();
            Application.DoEvents();

            Assert.True(surface.IsPrivacyCoverVisible);
            Assert.NotNull(form.Controls.Find("layersCard", true).FirstOrDefault());
            var list = form.Controls.Find("layerListBox", true).FirstOrDefault() as ListBox;
            Assert.Single(list!.Items);
        });
    }

    [Fact]
    public void LayersAndSession_RemainReachable_At880x640()
    {
        RunSta(() =>
        {
            using var form = ShowForm(new Size(880, 640));
            var layers = form.Controls.Find("layersCard", true).FirstOrDefault() as Panel;
            var session = form.Controls.Find("sessionCard", true).FirstOrDefault() as Panel;
            Assert.NotNull(layers);
            Assert.NotNull(session);
            Assert.True(layers!.AutoScroll);
            Assert.True(session!.AutoScroll);

            var add = form.Controls.Find("addLayerButton", true).FirstOrDefault() as Button;
            var start = form.Controls.Find("startStreamButton", true).FirstOrDefault() as Button;
            Assert.NotNull(add);
            Assert.NotNull(start);
            Assert.True(add!.Width > 0 && add.Height > 0);
            Assert.True(start!.Width > 0 && start.Height > 0);
        });
    }

    private static void SelectSource(ComboBox addBox, string displayName)
    {
        for (var i = 0; i < addBox.Items.Count; i++)
        {
            if (string.Equals(addBox.Items[i]?.ToString(), displayName, StringComparison.Ordinal))
            {
                addBox.SelectedIndex = i;
                return;
            }
        }

        throw new InvalidOperationException("Source was not in the add list: " + displayName);
    }

    private static MainForm ShowForm(Size size)
    {
        Application.EnableVisualStyles();
        var form = new MainForm();
        form.SuppressFirstRunGuide = true;
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new Point(-4000, -4000);
        form.WindowState = FormWindowState.Normal;
        form.Size = size;
        form.Show();
        form.PerformLayout();
        Application.DoEvents();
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
        Assert.True(done.Wait(TimeSpan.FromSeconds(30)), "STA layer/session test timed out.");
        if (threadFault is not null)
        {
            throw threadFault;
        }
    }
}
