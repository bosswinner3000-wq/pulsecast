using System.Drawing;
using System.Windows.Forms;
using PulseCast.App.Capture;
using PulseCast.App.UI;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Milestone 3.1 review: idle portrait preview uses portrait placement and 9×16 transform.</summary>
public class HonestPreviewIdlePortraitTests
{
    [Fact]
    public void IdlePortraitPreview_MapsSourcesAndSelectionToPortraitPlacement()
    {
        RunSta(() =>
        {
            var slot = new PreviewFrameSlot();
            var verticalSlot = new PreviewFrameSlot();
            var layers = new PreviewLayerGraph();
            var vertical = new VerticalCanvas();
            var camera = layers.AddFromCatalog(PreviewLayerKind.CameraStub);
            layers.Select(camera.Id);

            using var surface = new HonestPreviewSurface(slot, layers, vertical, verticalSlot)
            {
                Size = new Size(640, 360)
            };
            surface.CreateControl();

            var landscapeRect = surface.GetIdleLayerClientRect(camera);
            var landscapeDest = surface.GetIdleCanvasDest();
            Assert.True(landscapeDest.Width > landscapeDest.Height);

            surface.SetShowVertical(true);
            Application.DoEvents();

            var portraitDest = surface.GetIdleCanvasDest();
            var portraitRect = surface.GetIdleLayerClientRect(camera);
            var placement = vertical.EnsurePlacement(camera);

            Assert.True(portraitDest.Height > portraitDest.Width);
            Assert.NotEqual(camera.X, placement.X);
            Assert.Equal(
                portraitDest.X + (int)Math.Round(placement.X * portraitDest.Width),
                portraitRect.X);
            Assert.Equal(
                portraitDest.Y + (int)Math.Round(placement.Y * portraitDest.Height),
                portraitRect.Y);
            Assert.NotEqual(landscapeRect.X, portraitRect.X);
        });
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
        Assert.True(done.Wait(TimeSpan.FromSeconds(20)), "STA idle portrait preview test timed out.");
        if (threadFault is not null)
        {
            throw threadFault;
        }
    }
}
