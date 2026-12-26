using PulseCast.App.Capture;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Milestone 2.3: portrait drag/resize uses vertical placements, not landscape geometry.</summary>
public class PreviewLayerHitTestVerticalTests
{
    [Fact]
    public void HitGeometry_FindsPortraitBodyAndSouthEastHandle()
    {
        var placement = VerticalLayerPlacement.CreateDefault(PreviewLayerKind.CameraStub);
        var body = PreviewLayerHitTest.HitGeometry(
            placement.X,
            placement.Y,
            placement.Width,
            placement.Height,
            placement.X + placement.Width / 2f,
            placement.Y + placement.Height / 2f);
        Assert.Equal(PreviewLayerHitTest.Handle.Body, body);

        var se = PreviewLayerHitTest.HitGeometry(
            placement.X,
            placement.Y,
            placement.Width,
            placement.Height,
            placement.X + placement.Width,
            placement.Y + placement.Height);
        Assert.Equal(PreviewLayerHitTest.Handle.SouthEast, se);
    }

    [Fact]
    public void ApplyDragGeometry_MovesAndClampsPortraitPlacement()
    {
        var placement = new VerticalLayerPlacement
        {
            X = 0.2f,
            Y = 0.2f,
            Width = 0.3f,
            Height = 0.3f
        };

        PreviewLayerHitTest.ApplyDragGeometry(placement, PreviewLayerHitTest.Handle.Body, 0.1f, 0.05f);
        Assert.Equal(0.3f, placement.X, 3);
        Assert.Equal(0.25f, placement.Y, 3);

        PreviewLayerHitTest.ApplyDragGeometry(placement, PreviewLayerHitTest.Handle.Body, 2f, 2f);
        Assert.True(placement.X + placement.Width <= 1.0001f);
        Assert.True(placement.Y + placement.Height <= 1.0001f);
    }

    [Fact]
    public void ApplyDragGeometry_DoesNotMutateLandscapeLayer()
    {
        var layer = PreviewLayer.CreateDefault(PreviewLayerKind.CameraStub);
        var landscapeX = layer.X;
        var landscapeY = layer.Y;
        var placement = VerticalLayerPlacement.CreateDefault(PreviewLayerKind.CameraStub);

        PreviewLayerHitTest.ApplyDragGeometry(placement, PreviewLayerHitTest.Handle.SouthEast, 0.05f, 0.05f);

        Assert.Equal(landscapeX, layer.X);
        Assert.Equal(landscapeY, layer.Y);
        Assert.True(placement.Width > VerticalLayerPlacement.CreateDefault(PreviewLayerKind.CameraStub).Width);
    }
}
