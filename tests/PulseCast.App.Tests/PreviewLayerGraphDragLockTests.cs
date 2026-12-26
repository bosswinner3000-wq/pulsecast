using PulseCast.App.Capture;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Milestone 3.1 review: preview drag mutates geometry under the graph lock.</summary>
public class PreviewLayerGraphDragLockTests
{
    [Fact]
    public void ApplyDrag_UpdatesGeometryUnderGraphLock()
    {
        var graph = new PreviewLayerGraph();
        var layer = graph.AddFromCatalog(PreviewLayerKind.Image);
        graph.SetGeometry(layer.Id, 0.20f, 0.20f, 0.30f, 0.30f);
        var startX = layer.X;
        var startY = layer.Y;

        graph.ApplyDrag(layer.Id, PreviewLayerHitTest.Handle.Body, dx: 0.05f, dy: -0.04f);

        Assert.Equal(startX + 0.05f, layer.X, 3);
        Assert.Equal(startY - 0.04f, layer.Y, 3);
        Assert.True(layer.X + layer.Width <= 1.0001f);
        Assert.True(layer.Y + layer.Height <= 1.0001f);
    }

    [Fact]
    public void ApplyDrag_ConcurrentWithPaintSnapshot_DoesNotTearGeometry()
    {
        var graph = new PreviewLayerGraph();
        var layer = graph.AddFromCatalog(PreviewLayerKind.Image);
        graph.SetGeometry(layer.Id, 0.20f, 0.20f, 0.30f, 0.30f);

        Parallel.For(0, 64, i =>
        {
            if (i % 2 == 0)
            {
                graph.ApplyDrag(layer.Id, PreviewLayerHitTest.Handle.Body, dx: 0.001f, dy: 0.001f);
            }
            else
            {
                foreach (var paint in graph.SnapshotVisiblePaint())
                {
                    Assert.True(paint.Width >= PreviewLayer.MinNormalizedSize);
                    Assert.True(paint.Height >= PreviewLayer.MinNormalizedSize);
                    Assert.True(paint.X >= 0f && paint.X + paint.Width <= 1.0001f);
                    Assert.True(paint.Y >= 0f && paint.Y + paint.Height <= 1.0001f);
                }
            }
        });
    }
}
