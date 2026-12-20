using PulseCast.App.Capture;
using PulseCast.App.Tests.Fakes;
using Xunit;

namespace PulseCast.App.Tests;

public class VerticalCanvasCompositorTests
{
    [Fact]
    public void Compose_ProducesPortraitSize_AndRecordsTelemetry()
    {
        var telemetry = new PipelineTelemetry();
        var vertical = new VerticalCanvas(4, 8) { Enabled = true };
        var layers = new PreviewLayerGraph();
        var landscape = SyntheticFrames.Solid(8, 4, 10, 20, 30);

        var portrait = VerticalCanvasCompositor.Compose(
            landscape,
            8,
            4,
            layers,
            vertical,
            telemetry);

        Assert.Equal(4 * 8 * 4, portrait.Length);
        Assert.Equal(1, telemetry.VerticalCanvasFrames);
        Assert.True(telemetry.MeanVerticalComposeLatencyMs >= 0);
    }

    [Fact]
    public void Compose_SixteenByNineBase_FitsIntoNineBySixteenCanvas()
    {
        var vertical = new VerticalCanvas(18, 32) { Enabled = true };
        var layers = new PreviewLayerGraph();
        var landscape = SyntheticFrames.Solid(32, 18, 7, 8, 9);

        var portrait = VerticalCanvasCompositor.Compose(landscape, 32, 18, layers, vertical);

        Assert.Equal(18 * 32 * 4, portrait.Length);
        Assert.Equal(18, vertical.Width);
        Assert.Equal(32, vertical.Height);
        Assert.True(vertical.Width * 16 == vertical.Height * 9);
        var center = SyntheticFrames.Pixel(portrait, 18, 9, 16);
        Assert.Equal(7, center.B);
        Assert.Equal(8, center.G);
        Assert.Equal(9, center.R);
    }

    [Fact]
    public void Compose_AppliesVerticalLayerPlacement_NotLandscapeGeometry()
    {
        var vertical = new VerticalCanvas(8, 16) { Enabled = true };
        var layers = new PreviewLayerGraph();
        var cam = layers.AddFromCatalog(PreviewLayerKind.CameraStub);
        cam.X = 0f;
        cam.Y = 0f;
        cam.Width = 0.25f;
        cam.Height = 0.25f;
        cam.StubB = 11;
        cam.StubG = 22;
        cam.StubR = 33;

        vertical.SetPlacement(cam.Id, new VerticalLayerPlacement
        {
            X = 0.5f,
            Y = 0.5f,
            Width = 0.5f,
            Height = 0.5f
        });

        var landscape = SyntheticFrames.Solid(8, 4, 0, 0, 0);
        var portrait = VerticalCanvasCompositor.Compose(landscape, 8, 4, layers, vertical);

        var i = SyntheticFrames.PixelIndex(8, 7, 15);
        Assert.Equal(11, portrait[i]);
        Assert.Equal(22, portrait[i + 1]);
        Assert.Equal(33, portrait[i + 2]);

        Assert.Equal(0, portrait[0]);
        Assert.Equal(0, portrait[1]);
        Assert.Equal(0, portrait[2]);
    }

    [Fact]
    public void Compose_Disabled_ReturnsEmptyAndSkipsTelemetry()
    {
        var telemetry = new PipelineTelemetry();
        var vertical = new VerticalCanvas(4, 8) { Enabled = false };
        var layers = new PreviewLayerGraph();
        var landscape = SyntheticFrames.Solid(8, 4, 1, 2, 3);

        var portrait = VerticalCanvasCompositor.Compose(landscape, 8, 4, layers, vertical, telemetry);
        Assert.Empty(portrait);
        Assert.Equal(0, telemetry.VerticalCanvasFrames);
    }

    [Fact]
    public void Compose_CropInsets_ChangePortraitPixels()
    {
        var layers = new PreviewLayerGraph();
        var landscape = SplitHorizontal(8, 4, leftB: 10, rightB: 200);

        var uncropped = new VerticalCanvas(4, 8) { Enabled = true };
        var cropped = new VerticalCanvas(4, 8) { Enabled = true };
        cropped.SetCrop(0.5f, 0f, 0f, 0f);

        var a = VerticalCanvasCompositor.Compose(landscape, 8, 4, layers, uncropped);
        var b = VerticalCanvasCompositor.Compose(landscape, 8, 4, layers, cropped);

        Assert.Equal(a.Length, b.Length);
        Assert.False(a.AsSpan().SequenceEqual(b));
        Assert.Equal(200, SyntheticFrames.Pixel(b, 4, 0, 0).B);
    }

    [Fact]
    public void Compose_HiddenLayer_DoesNotPaintPortrait()
    {
        var vertical = new VerticalCanvas(8, 16) { Enabled = true };
        var layers = new PreviewLayerGraph();
        var cam = layers.AddFromCatalog(PreviewLayerKind.CameraStub);
        cam.Visible = false;
        cam.StubB = 90;
        cam.StubG = 91;
        cam.StubR = 92;
        vertical.SetPlacement(cam.Id, new VerticalLayerPlacement
        {
            X = 0f,
            Y = 0f,
            Width = 1f,
            Height = 1f
        });

        var portrait = VerticalCanvasCompositor.Compose(
            SyntheticFrames.Solid(8, 4, 1, 2, 3),
            8,
            4,
            layers,
            vertical);

        Assert.Equal(1, portrait[0]);
        Assert.Equal(2, portrait[1]);
        Assert.Equal(3, portrait[2]);
    }

    [Fact]
    public void Compose_ImageCropOnVerticalPlacement_UsesPortraitCropNotLandscapeCrop()
    {
        var vertical = new VerticalCanvas(4, 8) { Enabled = true };
        var layers = new PreviewLayerGraph();
        var image = layers.AddFromCatalog(PreviewLayerKind.Image);
        image.SetSourceBgra(SplitHorizontal(4, 2, leftB: 15, rightB: 240), 4, 2);
        image.CropLeft = 0f;
        image.CropRight = 0f;
        image.X = 0f;
        image.Y = 0f;
        image.Width = 1f;
        image.Height = 1f;

        vertical.SetPlacement(image.Id, new VerticalLayerPlacement
        {
            X = 0f,
            Y = 0f,
            Width = 1f,
            Height = 1f,
            CropLeft = 0.5f
        });

        var portrait = VerticalCanvasCompositor.Compose(
            SyntheticFrames.Solid(8, 4, 0, 0, 0),
            8,
            4,
            layers,
            vertical);

        Assert.Equal(240, portrait[0]);
    }

    [Fact]
    public void Compose_RejectsUndersizedLandscapeBuffer()
    {
        var vertical = new VerticalCanvas(4, 8) { Enabled = true };
        var layers = new PreviewLayerGraph();
        Assert.Throws<ArgumentException>(() =>
            VerticalCanvasCompositor.Compose(new byte[4], 8, 4, layers, vertical));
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
                buf[i + 1] = 0;
                buf[i + 2] = 0;
                buf[i + 3] = 255;
            }
        }

        return buf;
    }
}
