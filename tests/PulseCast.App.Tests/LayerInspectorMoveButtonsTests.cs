using System.Drawing;
using System.Windows.Forms;
using PulseCast.App.Capture;
using PulseCast.App.UI;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Milestone 3.1 review: Up/Down disable at list ends and with no selection.</summary>
public class LayerInspectorMoveButtonsTests
{
    [Fact]
    public void MoveButtons_DisableAtTopMiddleBottomAndEmptySelection()
    {
        RunSta(() =>
        {
            var graph = new PreviewLayerGraph();
            using var inspector = new LayerInspectorPanel(graph)
            {
                Size = new Size(280, 420)
            };
            inspector.CreateControl();

            var up = inspector.Controls.Find("moveLayerUpButton", true).FirstOrDefault() as Button;
            var down = inspector.Controls.Find("moveLayerDownButton", true).FirstOrDefault() as Button;
            var list = inspector.Controls.Find("layerListBox", true).FirstOrDefault() as ListBox;
            Assert.NotNull(up);
            Assert.NotNull(down);
            Assert.NotNull(list);
            Assert.False(up!.Enabled);
            Assert.False(down!.Enabled);

            var first = graph.AddFromCatalog(PreviewLayerKind.Image);
            var middle = graph.AddFromCatalog(PreviewLayerKind.Text);
            var last = graph.AddFromCatalog(PreviewLayerKind.CameraStub);
            Application.DoEvents();

            graph.Select(first.Id);
            Application.DoEvents();
            Assert.False(up.Enabled);
            Assert.True(down.Enabled);

            graph.Select(middle.Id);
            Application.DoEvents();
            Assert.True(up.Enabled);
            Assert.True(down.Enabled);

            graph.Select(last.Id);
            Application.DoEvents();
            Assert.True(up.Enabled);
            Assert.False(down.Enabled);

            list!.ClearSelected();
            graph.Remove(first.Id);
            graph.Remove(middle.Id);
            graph.Remove(last.Id);
            Application.DoEvents();
            Assert.Null(graph.Selected);
            Assert.False(up.Enabled);
            Assert.False(down.Enabled);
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
        Assert.True(done.Wait(TimeSpan.FromSeconds(20)), "STA Up/Down enabled-state test timed out.");
        if (threadFault is not null)
        {
            throw threadFault;
        }
    }
}
