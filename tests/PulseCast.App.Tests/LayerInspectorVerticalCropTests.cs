using System.Drawing;
using System.Windows.Forms;
using PulseCast.App.Capture;
using PulseCast.App.Tests.Fakes;
using PulseCast.App.UI;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Milestone 2.3: inspector crop edits VerticalCanvas while Vertical is on.</summary>
[Collection("PulseCastConfigFile")]
public class LayerInspectorVerticalCropTests
{
    [Fact]
    public void VerticalCropControls_UpdateCanvasCrop_WithoutChangingLandscapeLayerCrop()
    {
        RunSta(() =>
        {
            var graph = new PreviewLayerGraph();
            var vertical = new VerticalCanvas(8, 16);
            var image = graph.AddFromCatalog(PreviewLayerKind.Image);
            graph.SetCrop(image.Id, 0.10f, 0.05f, 0.10f, 0.05f);

            using var inspector = new LayerInspectorPanel(graph, vertical)
            {
                Size = new Size(280, 420)
            };
            inspector.CreateControl();
            inspector.SetEditVertical(true);

            var cropLeft = inspector.Controls.Find("layerCropLeft", true).FirstOrDefault() as NumericUpDown;
            var cropTop = inspector.Controls.Find("layerCropTop", true).FirstOrDefault() as NumericUpDown;
            Assert.NotNull(cropLeft);
            Assert.NotNull(cropTop);

            cropLeft!.Value = 25;
            cropTop!.Value = 10;
            Application.DoEvents();

            Assert.Equal(0.25f, vertical.CropLeft, 3);
            Assert.Equal(0.10f, vertical.CropTop, 3);
            Assert.Equal(0.10f, image.CropLeft, 3);
            Assert.Equal(0.05f, image.CropTop, 3);

            var landscape = SplitHorizontal(8, 4, leftB: 10, rightB: 200);
            var portrait = VerticalCanvasCompositor.Compose(landscape, 8, 4, graph, Enable(vertical));
            Assert.Equal(200, SyntheticFrames.Pixel(portrait, 8, 0, 0).B);

            inspector.SetEditVertical(false);
            cropLeft.Value = 40;
            Application.DoEvents();
            Assert.Equal(0.40f, image.CropLeft, 3);
            Assert.Equal(0.25f, vertical.CropLeft, 3);
        });
    }

    [Fact]
    public void RemovingLayer_DropsVerticalPlacement()
    {
        RunSta(() =>
        {
            var graph = new PreviewLayerGraph();
            var vertical = new VerticalCanvas();
            var cam = graph.AddFromCatalog(PreviewLayerKind.CameraStub);
            vertical.EnsurePlacement(cam);
            Assert.True(vertical.TryGetPlacement(cam.Id, out _));

            using var inspector = new LayerInspectorPanel(graph, vertical);
            inspector.CreateControl();
            var remove = inspector.Controls.Find("removeLayerButton", true).FirstOrDefault() as Button;
            Assert.NotNull(remove);
            remove!.PerformClick();
            Application.DoEvents();

            Assert.Empty(graph.Layers);
            Assert.False(vertical.TryGetPlacement(cam.Id, out _));
        });
    }

    [Fact]
    public void MainForm_VerticalToggle_RoutesInspectorCropToVerticalCanvas()
    {
        RunSta(() =>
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
            SelectSource(addBox!, "Image");
            addButton!.PerformClick();
            Application.DoEvents();

            var cropLeft = form.Controls.Find("layerCropLeft", true).FirstOrDefault() as NumericUpDown;
            Assert.NotNull(cropLeft);
            cropLeft!.Value = 15;
            Application.DoEvents();

            var image = form.SessionService.Layers.Selected;
            Assert.NotNull(image);
            Assert.Equal(0.15f, image!.CropLeft, 3);
            Assert.Equal(0f, form.SessionService.Vertical.CropLeft);

            var toggle = form.Controls.Find("verticalCanvasToggle", true).FirstOrDefault() as CheckBox;
            Assert.NotNull(toggle);
            toggle!.Checked = true;
            Application.DoEvents();

            cropLeft.Value = 30;
            Application.DoEvents();

            Assert.Equal(0.30f, form.SessionService.Vertical.CropLeft, 3);
            Assert.Equal(0.15f, image.CropLeft, 3);

            var inspector = form.Controls.Find("layerInspectorPanel", true).FirstOrDefault() as LayerInspectorPanel;
            Assert.NotNull(inspector);
            Assert.True(inspector!.EditVertical);
        });
    }

    private static VerticalCanvas Enable(VerticalCanvas canvas)
    {
        canvas.Enabled = true;
        return canvas;
    }

    private static byte[] SplitHorizontal(int width, int height, byte leftB, byte rightB)
    {
        var buf = new byte[width * height * 4];
        var mid = width / 2;
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var i = SyntheticFrames.PixelIndex(width, x, y);
                buf[i] = x < mid ? leftB : rightB;
                buf[i + 3] = 255;
            }
        }

        return buf;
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
        Assert.True(done.Wait(TimeSpan.FromSeconds(30)), "STA vertical crop test timed out.");
        if (threadFault is not null)
        {
            throw threadFault;
        }
    }
}
