using PulseCast.App.Capture;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Milestone 2.2: overlays paint onto the same canvas the encode pipe sees.</summary>
public class LayerOverlayCompositorTests
{
    [Fact]
    public void Apply_CameraStub_BlitsPlaceholderIntoRect()
    {
        var canvas = Solid(8, 8, 0, 0, 0);
        var graph = new PreviewLayerGraph();
        var cam = graph.AddFromCatalog(PreviewLayerKind.CameraStub);
        cam.X = 0.5f;
        cam.Y = 0.5f;
        cam.Width = 0.5f;
        cam.Height = 0.5f;
        cam.StubB = 40;
        cam.StubG = 80;
        cam.StubR = 200;

        LayerOverlayCompositor.Apply(canvas, 8, 8, graph);

        // Bottom-right quadrant should pick up stub color (not pure black).
        var i = PixelIndex(8, 6, 6);
        Assert.Equal(40, canvas[i]);
        Assert.Equal(80, canvas[i + 1]);
        Assert.Equal(200, canvas[i + 2]);
        // Top-left stays base black.
        Assert.Equal(0, canvas[0]);
    }

    [Fact]
    public void Apply_HiddenLayer_DoesNotPaint()
    {
        var canvas = Solid(4, 4, 1, 2, 3);
        var graph = new PreviewLayerGraph();
        var cam = graph.AddFromCatalog(PreviewLayerKind.CameraStub);
        cam.Visible = false;
        cam.StubB = 255;
        cam.StubG = 0;
        cam.StubR = 0;

        LayerOverlayCompositor.Apply(canvas, 4, 4, graph);
        Assert.Equal(1, canvas[0]);
        Assert.Equal(2, canvas[1]);
        Assert.Equal(3, canvas[2]);
    }

    [Fact]
    public void Apply_OpacityHalf_BlendsTowardLayer()
    {
        var canvas = Solid(4, 4, 0, 0, 0);
        var graph = new PreviewLayerGraph();
        var image = graph.AddFromCatalog(PreviewLayerKind.Image);
        image.X = 0f;
        image.Y = 0f;
        image.Width = 1f;
        image.Height = 1f;
        image.Opacity = 0.5f;
        image.SetSolidSource(2, 2, 0, 0, 254);

        LayerOverlayCompositor.Apply(canvas, 4, 4, graph);
        Assert.InRange(canvas[2], 100, 160);
    }

    [Fact]
    public void Apply_Crop_SkipsInsetSourceEdges()
    {
        // 4x4 source: left two columns red, right two blue. Crop left 50% → only blue remains.
        var source = new byte[4 * 4 * 4];
        for (var y = 0; y < 4; y++)
        {
            for (var x = 0; x < 4; x++)
            {
                var i = (y * 4 + x) * 4;
                if (x < 2)
                {
                    source[i] = 0;
                    source[i + 1] = 0;
                    source[i + 2] = 255;
                    source[i + 3] = 255;
                }
                else
                {
                    source[i] = 255;
                    source[i + 1] = 0;
                    source[i + 2] = 0;
                    source[i + 3] = 255;
                }
            }
        }

        var canvas = Solid(4, 4, 0, 0, 0);
        var graph = new PreviewLayerGraph();
        var image = graph.AddFromCatalog(PreviewLayerKind.Image);
        image.X = 0f;
        image.Y = 0f;
        image.Width = 1f;
        image.Height = 1f;
        image.SetSourceBgra(source, 4, 4);
        image.CropLeft = 0.5f;

        LayerOverlayCompositor.Apply(canvas, 4, 4, graph);
        Assert.Equal(255, canvas[0]);
        Assert.Equal(0, canvas[2]);
    }

    [Fact]
    public void Apply_TextLayer_PaintsNonBlackPixels()
    {
        var canvas = Solid(32, 16, 0, 0, 0);
        var graph = new PreviewLayerGraph();
        var text = graph.AddFromCatalog(PreviewLayerKind.Text);
        text.X = 0f;
        text.Y = 0f;
        text.Width = 1f;
        text.Height = 1f;
        text.TextContent = "Hi";

        LayerOverlayCompositor.Apply(canvas, 32, 16, graph);
        Assert.Contains(canvas, b => b > 0);
    }

    [Fact]
    public void D3DComposeThenOverlay_MatchesEncodePathOrder()
    {
        var compositor = new D3D11FrameCompositor(8, 8, CompositionMode.Letterbox);
        var src = Solid(8, 4, 10, 10, 10);
        var frame = compositor.Compose(src, 8, 4);

        var graph = new PreviewLayerGraph();
        var cam = graph.AddFromCatalog(PreviewLayerKind.CameraStub);
        cam.X = 0.75f;
        cam.Y = 0.75f;
        cam.Width = 0.25f;
        cam.Height = 0.25f;
        cam.StubB = 7;
        cam.StubG = 8;
        cam.StubR = 9;

        LayerOverlayCompositor.Apply(frame, 8, 8, graph);
        var i = PixelIndex(8, 7, 7);
        Assert.Equal(7, frame[i]);
        Assert.Equal(8, frame[i + 1]);
        Assert.Equal(9, frame[i + 2]);
    }

    private static int PixelIndex(int width, int x, int y) => (y * width + x) * 4;

    private static byte[] Solid(int w, int h, byte b, byte g, byte r, byte a = 255)
    {
        var buf = new byte[w * h * 4];
        for (var i = 0; i < buf.Length; i += 4)
        {
            buf[i] = b;
            buf[i + 1] = g;
            buf[i + 2] = r;
            buf[i + 3] = a;
        }

        return buf;
    }
}
