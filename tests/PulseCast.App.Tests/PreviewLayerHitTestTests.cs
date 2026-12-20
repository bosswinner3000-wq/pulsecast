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

    [Fact]
    public void HiddenOrOutside_ReturnsNone()
    {
        var layer = PreviewLayer.CreateDefault(PreviewLayerKind.Image);
        layer.X = 0.2f;
        layer.Y = 0.2f;
        layer.Width = 0.3f;
        layer.Height = 0.3f;

        Assert.Equal(PreviewLayerHitTest.Handle.None, PreviewLayerHitTest.Hit(layer, 0.05f, 0.05f));
        layer.Visible = false;
        Assert.Equal(PreviewLayerHitTest.Handle.None, PreviewLayerHitTest.Hit(layer, 0.35f, 0.35f));
    }

    [Fact]
    public void CornerHits_CoverAllFourHandles()
    {
        var layer = PreviewLayer.CreateDefault(PreviewLayerKind.CameraStub);
        layer.X = 0.2f;
        layer.Y = 0.2f;
        layer.Width = 0.4f;
        layer.Height = 0.4f;

        Assert.Equal(PreviewLayerHitTest.Handle.NorthWest, PreviewLayerHitTest.Hit(layer, 0.20f, 0.20f));
        Assert.Equal(PreviewLayerHitTest.Handle.NorthEast, PreviewLayerHitTest.Hit(layer, 0.60f, 0.20f));
        Assert.Equal(PreviewLayerHitTest.Handle.SouthWest, PreviewLayerHitTest.Hit(layer, 0.20f, 0.60f));
        Assert.Equal(PreviewLayerHitTest.Handle.SouthEast, PreviewLayerHitTest.Hit(layer, 0.60f, 0.60f));
    }

    [Fact]
    public void ApplyDrag_NorthWest_MovesOriginAndShrinks()
    {
        var layer = PreviewLayer.CreateDefault(PreviewLayerKind.Image);
        layer.X = 0.2f;
        layer.Y = 0.2f;
        layer.Width = 0.4f;
        layer.Height = 0.4f;

        PreviewLayerHitTest.ApplyDrag(layer, PreviewLayerHitTest.Handle.NorthWest, dx: 0.05f, dy: 0.05f);
        Assert.Equal(0.25f, layer.X, 3);
        Assert.Equal(0.25f, layer.Y, 3);
        Assert.Equal(0.35f, layer.Width, 3);
        Assert.Equal(0.35f, layer.Height, 3);
    }

    [Fact]
    public void ApplyDrag_SouthWestAndNorthEast_ResizeOppositeAxes()
    {
        var sw = PreviewLayer.CreateDefault(PreviewLayerKind.Text);
        sw.X = 0.2f;
        sw.Y = 0.2f;
        sw.Width = 0.4f;
        sw.Height = 0.3f;
        PreviewLayerHitTest.ApplyDrag(sw, PreviewLayerHitTest.Handle.SouthWest, dx: 0.05f, dy: 0.05f);
        Assert.Equal(0.25f, sw.X, 3);
        Assert.Equal(0.2f, sw.Y, 3);
        Assert.Equal(0.35f, sw.Width, 3);
        Assert.Equal(0.35f, sw.Height, 3);

        var ne = PreviewLayer.CreateDefault(PreviewLayerKind.Text);
        ne.X = 0.2f;
        ne.Y = 0.2f;
        ne.Width = 0.4f;
        ne.Height = 0.3f;
        PreviewLayerHitTest.ApplyDrag(ne, PreviewLayerHitTest.Handle.NorthEast, dx: 0.05f, dy: 0.05f);
        Assert.Equal(0.2f, ne.X, 3);
        Assert.Equal(0.25f, ne.Y, 3);
        Assert.Equal(0.45f, ne.Width, 3);
        Assert.Equal(0.25f, ne.Height, 3);
    }

    [Fact]
    public void ApplyDrag_None_LeavesGeometryUnchanged()
    {
        var layer = PreviewLayer.CreateDefault(PreviewLayerKind.Image);
        var x = layer.X;
        var y = layer.Y;
        PreviewLayerHitTest.ApplyDrag(layer, PreviewLayerHitTest.Handle.None, 0.2f, 0.2f);
        Assert.Equal(x, layer.X);
        Assert.Equal(y, layer.Y);
    }

    [Fact]
    public void HitAndApply_RejectNullLayer()
    {
        Assert.Throws<ArgumentNullException>(() => PreviewLayerHitTest.Hit(null!, 0.1f, 0.1f));
        Assert.Throws<ArgumentNullException>(() => PreviewLayerHitTest.ApplyDrag(null!, PreviewLayerHitTest.Handle.Body, 0.1f, 0.1f));
    }

    [Fact]
    public void HandleSize_IsClampedToSafeRange()
    {
        var layer = PreviewLayer.CreateDefault(PreviewLayerKind.Image);
        layer.X = 0.1f;
        layer.Y = 0.1f;
        layer.Width = 0.5f;
        layer.Height = 0.5f;

        // Tiny requested handle still uses the 0.01 floor, so the extreme corner hits NW.
        Assert.Equal(PreviewLayerHitTest.Handle.NorthWest, PreviewLayerHitTest.Hit(layer, 0.105f, 0.105f, handleSize: 0.0001f));
        // Oversized handle is capped at 0.08, so a point 0.09 in from the origin is body.
        Assert.Equal(PreviewLayerHitTest.Handle.Body, PreviewLayerHitTest.Hit(layer, 0.19f, 0.19f, handleSize: 0.5f));
    }
}
