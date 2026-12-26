using PulseCast.App.Capture;
using PulseCast.App.Tests.Fakes;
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
    public void Apply_ScreenAndCameraPip_BlitsInsideLayoutRect_NotCanvasCorner()
    {
        var canvas = Solid(8, 8, 9, 8, 7);
        var graph = new PreviewLayerGraph();
        var layouts = new LayoutSession(graph);
        layouts.Apply(NamedLayoutKind.ScreenAndCamera);
        var camera = Assert.Single(graph.Layers, l => l.Kind == PreviewLayerKind.CameraStub);
        camera.StubB = 50;
        camera.StubG = 51;
        camera.StubR = 52;

        LayerOverlayCompositor.Apply(canvas, 8, 8, graph);

        Assert.Equal(9, canvas[0]);
        var pip = SyntheticFrames.LastPixelInsideLayer(8, 8, camera.X, camera.Y, camera.Width, camera.Height);
        Assert.Equal(50, canvas[pip]);
        Assert.Equal(51, canvas[pip + 1]);
        Assert.Equal(52, canvas[pip + 2]);
        var corner = PixelIndex(8, 7, 7);
        Assert.Equal(9, canvas[corner]);
        Assert.Equal(8, canvas[corner + 1]);
        Assert.Equal(7, canvas[corner + 2]);
    }

    [Fact]
    public void Apply_ScreenAndCamera_KeepsUserMovedPipAfterLayoutRoundTrip()
    {
        var canvas = Solid(8, 8, 9, 8, 7);
        var graph = new PreviewLayerGraph();
        var layouts = new LayoutSession(graph);
        layouts.Apply(NamedLayoutKind.ScreenAndCamera);
        var camera = Assert.Single(graph.Layers, l => l.Kind == PreviewLayerKind.CameraStub);
        camera.StubB = 50;
        camera.StubG = 51;
        camera.StubR = 52;
        graph.SetGeometry(camera.Id, 0f, 0f, 0.5f, 0.5f);

        layouts.Apply(NamedLayoutKind.Screen);
        layouts.Apply(NamedLayoutKind.ScreenAndCamera);
        LayerOverlayCompositor.Apply(canvas, 8, 8, graph);

        Assert.Equal(50, canvas[0]);
        Assert.Equal(51, canvas[1]);
        Assert.Equal(52, canvas[2]);
        var corner = PixelIndex(8, 7, 7);
        Assert.Equal(9, canvas[corner]);
    }

    [Fact]
    public void Apply_PhoneAndVirtualCameraStubs_BlitPlaceholderColors()
    {
        var canvas = Solid(8, 8, 0, 0, 0);
        var graph = new PreviewLayerGraph();
        var phone = graph.AddFromSource(SourceKind.YourPhone);
        phone.X = 0f;
        phone.Y = 0f;
        phone.Width = 0.5f;
        phone.Height = 0.5f;
        phone.StubB = 14;
        phone.StubG = 15;
        phone.StubR = 16;
        var virt = graph.AddFromSource(SourceKind.VirtualCamera);
        virt.X = 0.5f;
        virt.Y = 0.5f;
        virt.Width = 0.5f;
        virt.Height = 0.5f;
        virt.StubB = 24;
        virt.StubG = 25;
        virt.StubR = 26;

        LayerOverlayCompositor.Apply(canvas, 8, 8, graph);

        Assert.Equal(14, canvas[0]);
        var i = PixelIndex(8, 7, 7);
        Assert.Equal(24, canvas[i]);
        Assert.Equal(25, canvas[i + 1]);
        Assert.Equal(26, canvas[i + 2]);
    }

    [Fact]
    public void Apply_PhoneStub_BlitsLiveFrames_ThenStubAfterClear()
    {
        var canvas = Solid(8, 8, 1, 1, 1);
        var graph = new PreviewLayerGraph();
        var phone = graph.AddFromSource(SourceKind.YourPhone);
        phone.X = 0f;
        phone.Y = 0f;
        phone.Width = 1f;
        phone.Height = 1f;
        phone.StubB = 70;
        phone.StubG = 71;
        phone.StubR = 72;
        phone.SetSolidSource(8, 8, 11, 22, 33);

        LayerOverlayCompositor.Apply(canvas, 8, 8, graph);
        Assert.Equal(11, canvas[0]);
        Assert.Equal(22, canvas[1]);
        Assert.Equal(33, canvas[2]);
        Assert.True(phone.HasLiveCapture);
        Assert.False(phone.IsDeviceStub);

        phone.ClearSource();
        canvas = Solid(8, 8, 1, 1, 1);
        LayerOverlayCompositor.Apply(canvas, 8, 8, graph);
        Assert.Equal(70, canvas[0]);
        Assert.Equal(71, canvas[1]);
        Assert.Equal(72, canvas[2]);
        Assert.True(phone.IsDeviceStub);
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
        // Letterbox bars stay black; overlay is painted on the composed canvas.
        Assert.Equal(0, frame[0]);
    }

    [Fact]
    public void Apply_LaterLayer_PaintsOnTop()
    {
        var canvas = Solid(4, 4, 0, 0, 0);
        var graph = new PreviewLayerGraph();
        var bottom = graph.AddFromCatalog(PreviewLayerKind.CameraStub);
        bottom.X = 0f;
        bottom.Y = 0f;
        bottom.Width = 1f;
        bottom.Height = 1f;
        bottom.StubB = 1;
        bottom.StubG = 2;
        bottom.StubR = 3;

        var top = graph.AddFromCatalog(PreviewLayerKind.CameraStub);
        top.X = 0f;
        top.Y = 0f;
        top.Width = 1f;
        top.Height = 1f;
        top.StubB = 9;
        top.StubG = 8;
        top.StubR = 7;

        LayerOverlayCompositor.Apply(canvas, 4, 4, graph);
        Assert.Equal(9, canvas[0]);
        Assert.Equal(8, canvas[1]);
        Assert.Equal(7, canvas[2]);
    }

    [Fact]
    public void Apply_ZeroOpacity_LeavesCanvasUnchanged()
    {
        var canvas = Solid(4, 4, 4, 5, 6);
        var graph = new PreviewLayerGraph();
        var cam = graph.AddFromCatalog(PreviewLayerKind.CameraStub);
        cam.X = 0f;
        cam.Y = 0f;
        cam.Width = 1f;
        cam.Height = 1f;
        cam.Opacity = 0f;
        cam.StubB = 255;
        cam.StubG = 0;
        cam.StubR = 0;

        LayerOverlayCompositor.Apply(canvas, 4, 4, graph);
        Assert.Equal(4, canvas[0]);
        Assert.Equal(5, canvas[1]);
        Assert.Equal(6, canvas[2]);
    }

    [Fact]
    public void Apply_ImageCatalogSample_PaintsBuiltInSolid()
    {
        var canvas = Solid(4, 4, 0, 0, 0);
        var graph = new PreviewLayerGraph();
        var image = graph.AddFromCatalog(PreviewLayerKind.Image);
        image.X = 0f;
        image.Y = 0f;
        image.Width = 1f;
        image.Height = 1f;

        LayerOverlayCompositor.Apply(canvas, 4, 4, graph);
        Assert.Equal(32, canvas[0]);
        Assert.Equal(140, canvas[1]);
        Assert.Equal(210, canvas[2]);
    }

    [Fact]
    public void Apply_CropTop_UsesLowerSourceRows()
    {
        var source = new byte[4 * 4 * 4];
        for (var y = 0; y < 4; y++)
        {
            for (var x = 0; x < 4; x++)
            {
                var i = (y * 4 + x) * 4;
                if (y < 2)
                {
                    source[i] = 0;
                    source[i + 1] = 0;
                    source[i + 2] = 255;
                }
                else
                {
                    source[i] = 0;
                    source[i + 1] = 255;
                    source[i + 2] = 0;
                }

                source[i + 3] = 255;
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
        image.CropTop = 0.5f;

        LayerOverlayCompositor.Apply(canvas, 4, 4, graph);
        Assert.Equal(0, canvas[0]);
        Assert.Equal(255, canvas[1]);
        Assert.Equal(0, canvas[2]);
    }

    [Fact]
    public void Apply_RejectsNullAndNonPositiveCanvas()
    {
        var graph = new PreviewLayerGraph();
        Assert.Throws<ArgumentNullException>(() => LayerOverlayCompositor.Apply(null!, 4, 4, graph));
        Assert.Throws<ArgumentNullException>(() => LayerOverlayCompositor.Apply(new byte[64], 4, 4, null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => LayerOverlayCompositor.Apply(new byte[64], 0, 4, graph));
        Assert.Throws<ArgumentOutOfRangeException>(() => LayerOverlayCompositor.Apply(new byte[64], 4, -1, graph));
    }

    [Fact]
    public void CropThenOverlay_KeepsEncodePathOrder()
    {
        var compositor = new D3D11FrameCompositor(4, 4, CompositionMode.Crop);
        var src = Solid(8, 4, 10, 20, 30);
        var frame = compositor.Compose(src, 8, 4);

        var graph = new PreviewLayerGraph();
        var cam = graph.AddFromCatalog(PreviewLayerKind.CameraStub);
        cam.X = 0f;
        cam.Y = 0f;
        cam.Width = 0.5f;
        cam.Height = 0.5f;
        cam.StubB = 1;
        cam.StubG = 2;
        cam.StubR = 3;

        LayerOverlayCompositor.Apply(frame, 4, 4, graph);
        Assert.Equal(1, frame[0]);
        Assert.Equal(2, frame[1]);
        Assert.Equal(3, frame[2]);
        var untouched = PixelIndex(4, 3, 3);
        Assert.Equal(10, frame[untouched]);
        Assert.Equal(20, frame[untouched + 1]);
        Assert.Equal(30, frame[untouched + 2]);
    }

    [Fact]
    public void ScaleThenOverlay_PaintsOnStretchedCanvas()
    {
        var compositor = new D3D11FrameCompositor(4, 4, CompositionMode.Scale);
        var src = Solid(2, 2, 11, 12, 13);
        var frame = compositor.Compose(src, 2, 2);

        var graph = new PreviewLayerGraph();
        var cam = graph.AddFromCatalog(PreviewLayerKind.CameraStub);
        cam.X = 0.5f;
        cam.Y = 0.5f;
        cam.Width = 0.5f;
        cam.Height = 0.5f;
        cam.StubB = 21;
        cam.StubG = 22;
        cam.StubR = 23;

        LayerOverlayCompositor.Apply(frame, 4, 4, graph);
        Assert.Equal(11, frame[0]);
        var i = PixelIndex(4, 3, 3);
        Assert.Equal(21, frame[i]);
        Assert.Equal(22, frame[i + 1]);
        Assert.Equal(23, frame[i + 2]);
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
