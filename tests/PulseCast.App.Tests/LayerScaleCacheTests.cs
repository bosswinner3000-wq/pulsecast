using PulseCast.App.Capture;
using PulseCast.App.Tests.Fakes;
using Xunit;

namespace PulseCast.App.Tests;

public class LayerScaleCacheTests
{
    [Theory]
    [InlineData(64, 36, 23, 17, 0f, 1f)]
    [InlineData(7, 5, 40, 30, 0.2f, 1f)]
    [InlineData(31, 19, 31, 19, 0f, 1f)]
    [InlineData(50, 40, 21, 13, 0.15f, 0.4f)]
    public void Apply_MatchesPerPixelReference(int srcW, int srcH, int destW, int destH, float crop, float opacity)
    {
        var random = new Random(7);
        var source = new byte[srcW * srcH * 4];
        random.NextBytes(source);
        var canvas = new byte[destW * destH * 4];
        random.NextBytes(canvas);
        var (graph, camera) = FullCanvasCamera();
        camera.CropLeft = crop;
        camera.CropTop = crop / 2;
        camera.CropRight = crop / 3;
        camera.CropBottom = crop;
        camera.Opacity = opacity;
        camera.SetSourceBgra(source, srcW, srcH);
        var expected = Reference(canvas, destW, destH, source, srcW, srcH, camera);

        LayerOverlayCompositor.Apply(canvas, destW, destH, graph);

        Assert.Equal(expected, canvas);
    }

    [Fact]
    public void Apply_ReusesScaledPixelsUntilFrameOrGeometryChanges()
    {
        var (graph, camera) = FullCanvasCamera();
        camera.SetSolidSource(16, 16, 10, 20, 30);
        var canvas = new byte[8 * 8 * 4];

        LayerOverlayCompositor.Apply(canvas, 8, 8, graph);
        Array.Clear(canvas);
        LayerOverlayCompositor.Apply(canvas, 8, 8, graph);
        Assert.Equal(1, camera.LandscapeScale.ScaleCount);
        Assert.Equal(10, canvas[0]);

        camera.X = 0.25f;
        camera.Width = 0.5f;
        LayerOverlayCompositor.Apply(canvas, 8, 8, graph);
        camera.X = 0f;
        LayerOverlayCompositor.Apply(canvas, 8, 8, graph);
        Assert.Equal(2, camera.LandscapeScale.ScaleCount);

        camera.CropLeft = 0.5f;
        LayerOverlayCompositor.Apply(canvas, 8, 8, graph);
        Assert.Equal(3, camera.LandscapeScale.ScaleCount);

        camera.SetSolidSource(16, 16, 90, 20, 30);
        LayerOverlayCompositor.Apply(canvas, 8, 8, graph);
        Assert.Equal(4, camera.LandscapeScale.ScaleCount);
        Assert.Equal(90, canvas[0]);
    }

    [Fact]
    public void Lanes_KeepSeparateCachesAndOutputs()
    {
        var (graph, camera) = FullCanvasCamera();
        camera.SetSolidSource(16, 16, 10, 20, 30);
        var vertical = new VerticalCanvas(8, 16) { Enabled = true };
        var placement = vertical.EnsurePlacement(camera);
        placement.X = 0f;
        placement.Y = 0f;
        placement.Width = 1f;
        placement.Height = 1f;
        var landscape = new byte[16 * 8 * 4];
        var portrait = new byte[8 * 16 * 4];

        for (var i = 0; i < 3; i++)
        {
            LayerOverlayCompositor.ApplyWithPlacements(portrait, 8, 16, graph, vertical);
            LayerOverlayCompositor.Apply(landscape, 16, 8, graph);
        }

        Assert.Equal(1, camera.LandscapeScale.ScaleCount);
        Assert.Equal(1, camera.VerticalScale.ScaleCount);
        Assert.ThrowsAny<Exception>(() => LayerOverlayCompositor.ApplyWithPlacements(new byte[4], 8, 16, graph, vertical));

        Array.Clear(landscape);
        LayerOverlayCompositor.Apply(landscape, 16, 8, graph);
        Assert.Equal(10, landscape[0]);
        Assert.Equal(10, portrait[0]);
    }

    [Fact]
    public void ClearSource_DropsCache_AndNextFrameIsRescaled()
    {
        var (graph, camera) = FullCanvasCamera();
        var canvas = new byte[8 * 8 * 4];
        camera.SetSolidSource(8, 8, 10, 20, 30);
        LayerOverlayCompositor.Apply(canvas, 8, 8, graph);

        camera.ClearSource();
        Assert.False(camera.LandscapeScale.HoldsPixels);

        camera.SetSolidSource(8, 8, 60, 20, 30);
        LayerOverlayCompositor.Apply(canvas, 8, 8, graph);
        Assert.Equal(60, canvas[0]);
    }

    [Fact]
    public void PooledBuffer_IsReturnedOnlyAfterTheLastReader()
    {
        var (_, camera) = FullCanvasCamera();
        var released = new List<byte[]>();
        var first = Pooled(1, released, out var firstBuffer);
        camera.TakeSourceFrame(first);
        first.Dispose();

        var reader = camera.AcquireSource()!;
        Assert.Same(firstBuffer, reader.Bgra);
        camera.TakeSourceFrame(Pooled(2, released, out var secondBuffer));
        Assert.Empty(released);
        Assert.Equal(1, reader.Bgra[0]);

        reader.Release();
        Assert.Same(firstBuffer, Assert.Single(released));
        camera.ClearSource();
        camera.ClearSource();
        Assert.Equal(2, released.Count);
        Assert.Same(secondBuffer, released[1]);
    }

    [Fact]
    public void TryGetSource_SpanIsNeverRecycled()
    {
        var (_, camera) = FullCanvasCamera();
        var released = new List<byte[]>();
        camera.TakeSourceFrame(Pooled(5, released, out _));

        Assert.True(camera.TryGetSource(out var span, out _, out _));
        camera.TakeSourceFrame(Pooled(6, released, out _));

        Assert.Empty(released);
        Assert.Equal(5, span[0]);
    }

    [Fact]
    public void UnpooledSample_IsStillCopied()
    {
        var (_, camera) = FullCanvasCamera();
        var buffer = SyntheticFrames.Solid(4, 4, 7, 7, 7);
        using var sample = new VideoFrameSample(4, 4, 0, 1, buffer, ownsBuffer: false);
        camera.TakeSourceFrame(sample);
        Array.Clear(buffer);

        Assert.True(camera.TryCopySource(out var copy, out _, out _));
        Assert.Equal(7, copy[0]);
    }

    [Fact]
    public void SteadyState_DoesNotAllocateFrameSizedBuffers()
    {
        var (graph, camera) = FullCanvasCamera();
        var source = new byte[320 * 240 * 4];
        var canvas = new byte[160 * 120 * 4];
        camera.SetSourceBgra(source, 320, 240);
        LayerOverlayCompositor.Apply(canvas, 160, 120, graph);
        camera.SetSourceBgra(source, 320, 240);
        LayerOverlayCompositor.Apply(canvas, 160, 120, graph);

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 10; i++)
        {
            camera.SetSourceBgra(source, 320, 240);
            LayerOverlayCompositor.Apply(canvas, 160, 120, graph);
        }

        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < canvas.Length);
    }

    private static (PreviewLayerGraph Graph, PreviewLayer Camera) FullCanvasCamera()
    {
        var graph = new PreviewLayerGraph();
        var camera = graph.AddFromCatalog(PreviewLayerKind.CameraStub);
        camera.X = 0f;
        camera.Y = 0f;
        camera.Width = 1f;
        camera.Height = 1f;
        return (graph, camera);
    }

    private static VideoFrameSample Pooled(byte value, List<byte[]> released, out byte[] buffer)
    {
        buffer = SyntheticFrames.Solid(4, 4, value, value, value);
        var sample = new VideoFrameSample(4, 4, 0, 1, buffer);
        sample.ReleaseOnDispose(released.Add);
        return sample;
    }

    private static byte[] Reference(byte[] canvas, int destW, int destH, byte[] source, int srcW, int srcH, PreviewLayer layer)
    {
        var result = (byte[])canvas.Clone();
        var left = (int)Math.Floor(layer.CropLeft * srcW);
        var top = (int)Math.Floor(layer.CropTop * srcH);
        var usableW = Math.Max(1, srcW - left - (int)Math.Floor(layer.CropRight * srcW));
        var usableH = Math.Max(1, srcH - top - (int)Math.Floor(layer.CropBottom * srcH));
        for (var y = 0; y < destH; y++)
        {
            for (var x = 0; x < destW; x++)
            {
                var si = ((top + y * usableH / destH) * srcW + left + x * usableW / destW) * 4;
                var di = (y * destW + x) * 4;
                for (var c = 0; c < 3; c++)
                {
                    result[di + c] = layer.Opacity >= 0.999f
                        ? source[si + c]
                        : (byte)Math.Clamp(result[di + c] + (int)((source[si + c] - result[di + c]) * layer.Opacity), 0, 255);
                }

                result[di + 3] = 255;
            }
        }

        return result;
    }
}
