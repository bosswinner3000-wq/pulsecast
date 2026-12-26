using PulseCast.App.Capture;
using Xunit;

namespace PulseCast.App.Tests;

public class VerticalLayerPlacementTests
{
    [Fact]
    public void Clamp_KeepsLayerInsidePortraitCanvas()
    {
        var placement = new VerticalLayerPlacement
        {
            X = 0.9f,
            Y = 0.9f,
            Width = 0.4f,
            Height = 0.4f
        };
        placement.Clamp();
        Assert.True(placement.X + placement.Width <= 1.0001f);
        Assert.True(placement.Y + placement.Height <= 1.0001f);
        Assert.True(placement.Width >= PreviewLayer.MinNormalizedSize);
        Assert.True(placement.Height >= PreviewLayer.MinNormalizedSize);
    }

    [Fact]
    public void Clamp_RejectsTinySizeAndExtremeCrop()
    {
        var placement = new VerticalLayerPlacement
        {
            Width = 0.001f,
            Height = 0.001f,
            CropLeft = 0.9f,
            CropRight = 0.9f,
            CropTop = -1f,
            CropBottom = 2f
        };
        placement.Clamp();
        Assert.Equal(PreviewLayer.MinNormalizedSize, placement.Width);
        Assert.Equal(PreviewLayer.MinNormalizedSize, placement.Height);
        Assert.True(placement.CropLeft + placement.CropRight < 0.95f);
        Assert.Equal(0f, placement.CropTop);
        Assert.Equal(0.9f, placement.CropBottom);
    }

    [Theory]
    [InlineData(PreviewLayerKind.PhoneStub)]
    [InlineData(PreviewLayerKind.CaptureCardStub)]
    [InlineData(PreviewLayerKind.VirtualCameraStub)]
    [InlineData(PreviewLayerKind.CameraStub)]
    public void CreateDefault_DeviceStubs_StayInsidePortraitCanvas(PreviewLayerKind kind)
    {
        var placement = VerticalLayerPlacement.CreateDefault(kind);
        placement.Clamp();
        Assert.True(placement.X >= 0f);
        Assert.True(placement.Y >= 0f);
        Assert.True(placement.X + placement.Width <= 1.0001f);
        Assert.True(placement.Y + placement.Height <= 1.0001f);
        Assert.True(placement.Width >= PreviewLayer.MinNormalizedSize);
        Assert.True(placement.Height >= PreviewLayer.MinNormalizedSize);
    }
}
