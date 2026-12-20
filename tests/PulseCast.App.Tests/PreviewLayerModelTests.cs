using PulseCast.App.Capture;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Milestone 2.2: layer model clamps, source buffers, and camera-stub honesty.</summary>
public class PreviewLayerModelTests
{
    [Fact]
    public void CreateDefault_UnknownKind_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => PreviewLayer.CreateDefault((PreviewLayerKind)99));
    }

    [Fact]
    public void ClampGeometry_KeepsLayerInsideCanvas_AndOpacityInRange()
    {
        var layer = PreviewLayer.CreateDefault(PreviewLayerKind.Image);
        layer.X = -0.4f;
        layer.Y = 1.8f;
        layer.Width = 2f;
        layer.Height = 0.01f;
        layer.Opacity = 4f;

        layer.ClampGeometry();

        Assert.Equal(1f, layer.Width);
        Assert.Equal(PreviewLayer.MinNormalizedSize, layer.Height);
        Assert.Equal(0f, layer.X);
        Assert.Equal(1f - layer.Height, layer.Y, 5);
        Assert.Equal(1f, layer.Opacity);
    }

    [Fact]
    public void ClampCrop_ScalesOpposingInsetsBelowFullCover()
    {
        var layer = PreviewLayer.CreateDefault(PreviewLayerKind.Image);
        layer.CropLeft = 0.8f;
        layer.CropRight = 0.8f;
        layer.CropTop = -1f;
        layer.CropBottom = 2f;

        layer.ClampCrop();

        Assert.True(layer.CropLeft + layer.CropRight < 0.95f);
        Assert.Equal(0f, layer.CropTop);
        Assert.Equal(0.9f, layer.CropBottom);
        Assert.True(layer.CropTop + layer.CropBottom < 0.95f);
    }

    [Fact]
    public void SetSolidSource_RejectsNonPositiveSize()
    {
        var layer = PreviewLayer.CreateDefault(PreviewLayerKind.Image);
        Assert.Throws<ArgumentOutOfRangeException>(() => layer.SetSolidSource(0, 4, 1, 2, 3));
        Assert.Throws<ArgumentOutOfRangeException>(() => layer.SetSolidSource(4, -1, 1, 2, 3));
    }

    [Fact]
    public void SetSourceBgra_RejectsNullAndShortBuffers()
    {
        var layer = PreviewLayer.CreateDefault(PreviewLayerKind.Image);
        Assert.Throws<ArgumentNullException>(() => layer.SetSourceBgra(null!, 2, 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => layer.SetSourceBgra(new byte[16], 0, 2));
        Assert.Throws<ArgumentException>(() => layer.SetSourceBgra(new byte[4], 2, 2));
    }

    [Fact]
    public void TryGetSource_FalseUntilBufferAssigned()
    {
        var layer = PreviewLayer.CreateDefault(PreviewLayerKind.CameraStub);
        Assert.False(layer.TryGetSource(out _, out var w, out var h));
        Assert.Equal(0, w);
        Assert.Equal(0, h);

        layer.SetSolidSource(2, 2, 9, 8, 7);
        Assert.True(layer.TryGetSource(out var bgra, out w, out h));
        Assert.Equal(2, w);
        Assert.Equal(2, h);
        Assert.Equal(9, bgra[0]);
        Assert.Equal(8, bgra[1]);
        Assert.Equal(7, bgra[2]);
    }

    [Fact]
    public void CameraStub_HonestyNote_IsPlaceholderOnly()
    {
        var camera = PreviewLayer.CreateDefault(PreviewLayerKind.CameraStub);
        var image = PreviewLayer.CreateDefault(PreviewLayerKind.Image);
        Assert.Contains("placeholder", camera.HonestyNote, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("no live device", camera.HonestyNote, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(string.Empty, image.HonestyNote);
        Assert.False(image.IsCameraStub);
    }
}
