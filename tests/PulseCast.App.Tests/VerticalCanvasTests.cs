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
    public void Constructor_RejectsLandscapeAndNonPositiveSizes()
    {
        Assert.Throws<ArgumentException>(() => new VerticalCanvas(1920, 1080));
        Assert.Throws<ArgumentException>(() => new VerticalCanvas(8, 8));
        Assert.Throws<ArgumentOutOfRangeException>(() => new VerticalCanvas(0, 8));
        Assert.Throws<ArgumentOutOfRangeException>(() => new VerticalCanvas(4, 0));
    }

    [Fact]
    public void Constructor_EvenFloorsPortraitDimensions()
    {
        var canvas = new VerticalCanvas(5, 9);
        Assert.Equal(4, canvas.Width);
        Assert.Equal(8, canvas.Height);
        Assert.True(canvas.Width < canvas.Height);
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
        Assert.Equal(0.12f, placement.X);
        Assert.Equal(0.62f, placement.Y);
        Assert.Equal(0.76f, placement.Width);
        Assert.Equal(0.30f, placement.Height);
    }

    [Theory]
    [InlineData(PreviewLayerKind.Image, 0.10f, 0.08f, 0.36f, 0.18f)]
    [InlineData(PreviewLayerKind.Text, 0.10f, 0.88f, 0.80f, 0.08f)]
    public void EnsurePlacement_UsesKindSpecificPortraitDefaults(
        PreviewLayerKind kind,
        float x,
        float y,
        float width,
        float height)
    {
        var canvas = new VerticalCanvas();
        var layers = new PreviewLayerGraph();
        var layer = layers.AddFromCatalog(kind);
        var placement = canvas.EnsurePlacement(layer);
        Assert.Equal(x, placement.X);
        Assert.Equal(y, placement.Y);
        Assert.Equal(width, placement.Width);
        Assert.Equal(height, placement.Height);
    }

    [Fact]
    public void SetPlacement_ClampsGeometryAndCrop()
    {
        var canvas = new VerticalCanvas();
        canvas.SetPlacement("layer-a", new VerticalLayerPlacement
        {
            X = 1.4f,
            Y = -0.2f,
            Width = 0.8f,
            Height = 0.01f,
            CropLeft = 0.8f,
            CropRight = 0.8f
        });

        Assert.True(canvas.TryGetPlacement("layer-a", out var placement));
        Assert.True(placement.Width <= 1f);
        Assert.True(placement.Height >= PreviewLayer.MinNormalizedSize);
        Assert.True(placement.X + placement.Width <= 1.0001f);
        Assert.True(placement.Y >= 0f);
        Assert.True(placement.CropLeft + placement.CropRight < 0.95f);
    }

    [Fact]
    public void RemovePlacement_DropsStoredPortraitLayout()
    {
        var canvas = new VerticalCanvas();
        var layers = new PreviewLayerGraph();
        var cam = layers.AddFromCatalog(PreviewLayerKind.CameraStub);
        canvas.EnsurePlacement(cam);
        Assert.True(canvas.TryGetPlacement(cam.Id, out _));

        canvas.RemovePlacement(cam.Id);
        Assert.False(canvas.TryGetPlacement(cam.Id, out _));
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

    [Fact]
    public void CopyCrop_ReturnsConsistentSnapshotUnderConcurrentWrites()
    {
        var canvas = new VerticalCanvas();
        canvas.SetCrop(0.1f, 0.2f, 0.1f, 0.2f);
        var faults = 0;
        Parallel.For(0, 200, i =>
        {
            if (i % 2 == 0)
            {
                canvas.SetCrop(0.15f, 0.05f, 0.15f, 0.05f);
            }
            else
            {
                canvas.CopyCrop(out var left, out var top, out var right, out var bottom);
                if (left < 0f || top < 0f || right < 0f || bottom < 0f
                    || left + right >= 0.95f || top + bottom >= 0.95f)
                {
                    Interlocked.Increment(ref faults);
                }
            }
        });

        Assert.Equal(0, faults);
        canvas.CopyCrop(out var cropLeft, out var cropTop, out var cropRight, out var cropBottom);
        Assert.Equal(canvas.CropLeft, cropLeft);
        Assert.Equal(canvas.CropTop, cropTop);
        Assert.Equal(canvas.CropRight, cropRight);
        Assert.Equal(canvas.CropBottom, cropBottom);
    }

    [Fact]
    public void HonestyCopy_StatesAlsoSendToAndDeferredReceiverProof()
    {
        Assert.Contains("Also send to", VerticalCanvas.DualDestinationHonesty, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("landscape stays on the primary", VerticalCanvas.DualDestinationHonesty, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("pending", VerticalCanvas.DualDestinationHonesty, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("PulseCast Dev", VerticalCanvas.DualDestinationHonesty, StringComparison.Ordinal);
        Assert.DoesNotContain("not wired yet", VerticalCanvas.DualDestinationHonesty, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("preview only", VerticalCanvas.DualDestinationHonesty, StringComparison.OrdinalIgnoreCase);

        Assert.Contains("Save a copy", VerticalCanvas.RecordingHonesty, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("landscape", VerticalCanvas.RecordingHonesty, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Also send to", VerticalCanvas.RecordingHonesty, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Record to this PC", VerticalCanvas.RecordingHonesty, StringComparison.Ordinal);
        Assert.Contains("separate vertical file", VerticalCanvas.RecordingHonesty, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("preview/record", VerticalCanvas.DualDestinationHonesty, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("not merged", VerticalCanvas.RecordingHonesty, StringComparison.OrdinalIgnoreCase);
    }
}
