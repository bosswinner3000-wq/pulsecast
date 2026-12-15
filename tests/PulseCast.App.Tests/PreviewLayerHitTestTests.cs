using PulseCast.App.Capture;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Milestone 2.2: drag/resize hit targets on normalized preview space.</summary>
public class PreviewLayerHitTestTests
{
    [Fact]
    public void BodyHit_MovesLayerByDelta()
    {
        var layer = PreviewLayer.CreateDefault(PreviewLayerKind.CameraStub);
        layer.X = 0.2f;
        layer.Y = 0.2f;
        layer.Width = 0.3f;
        layer.Height = 0.3f;

        var handle = PreviewLayerHitTest.Hit(layer, 0.35f, 0.35f);
        Assert.Equal(PreviewLayerHitTest.Handle.Body, handle);

        PreviewLayerHitTest.ApplyDrag(layer, handle, dx: 0.1f, dy: 0.05f);
        Assert.Equal(0.3f, layer.X, 3);
        Assert.Equal(0.25f, layer.Y, 3);
        Assert.Equal(0.3f, layer.Width, 3);
        Assert.Equal(0.3f, layer.Height, 3);
    }

    [Fact]
    public void CornerHit_ResizesFromSouthEast()
    {
        var layer = PreviewLayer.CreateDefault(PreviewLayerKind.Image);
        layer.X = 0.1f;
        layer.Y = 0.1f;
        layer.Width = 0.4f;
        layer.Height = 0.4f;

        var handle = PreviewLayerHitTest.Hit(layer, 0.5f, 0.5f);
        Assert.Equal(PreviewLayerHitTest.Handle.SouthEast, handle);

        PreviewLayerHitTest.ApplyDrag(layer, handle, dx: 0.1f, dy: 0.05f);
        Assert.Equal(0.1f, layer.X, 3);
        Assert.Equal(0.1f, layer.Y, 3);
        Assert.Equal(0.5f, layer.Width, 3);
        Assert.Equal(0.45f, layer.Height, 3);
    }

    [Fact]
    public void ApplyDrag_ClampsInsideCanvas()
    {
        var layer = PreviewLayer.CreateDefault(PreviewLayerKind.Text);
        layer.X = 0.8f;
        layer.Y = 0.8f;
        layer.Width = 0.15f;
        layer.Height = 0.15f;

        PreviewLayerHitTest.ApplyDrag(layer, PreviewLayerHitTest.Handle.Body, dx: 0.5f, dy: 0.5f);
        Assert.True(layer.X + layer.Width <= 1.0001f);
        Assert.True(layer.Y + layer.Height <= 1.0001f);
    }
}
