using PulseCast.App.Capture;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Milestone 2.3: portrait canvas from the same sources with its own crop/layout.</summary>
public class VerticalCanvasTests
{
    [Fact]
    public void Defaults_ArePortraitNineBySixteen()
    {
        var canvas = new VerticalCanvas();
        Assert.False(canvas.Enabled);
        Assert.True(canvas.Width < canvas.Height);
        Assert.Equal(9, canvas.Width * 16 / canvas.Height); // 1080x1920 → 9:16 after even-floor
        Assert.Equal(1080, canvas.Width);
        Assert.Equal(1920, canvas.Height);
    }

    [Fact]
    public void EnsurePlacement_SeedsPortraitLayoutDistinctFromLandscape()
    {
        var canvas = new VerticalCanvas();
        var layers = new PreviewLayerGraph();
        var cam = layers.AddFromCatalog(PreviewLayerKind.CameraStub);

        var placement = canvas.EnsurePlacement(cam);
        Assert.NotEqual(cam.X, placement.X);
        Assert.True(placement.Width > 0 && placement.Height > 0);
        Assert.True(placement.X + placement.Width <= 1.0001f);
        Assert.True(placement.Y + placement.Height <= 1.0001f);
    }

    [Fact]
    public void SetCrop_ClampsLikeLayerCrop()
    {
        var canvas = new VerticalCanvas();
        canvas.SetCrop(0.2f, 0.1f, 0.2f, 0.1f);
        Assert.Equal(0.2f, canvas.CropLeft);
        Assert.Equal(0.1f, canvas.CropTop);

        canvas.SetCrop(0.8f, 0.8f, 0.8f, 0.8f);
        Assert.True(canvas.CropLeft + canvas.CropRight < 0.95f);
        Assert.True(canvas.CropTop + canvas.CropBottom < 0.95f);
    }
}
