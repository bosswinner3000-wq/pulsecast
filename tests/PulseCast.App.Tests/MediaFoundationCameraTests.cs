using System.Runtime.InteropServices;
using PulseCast.App.Capture.Camera;
using Xunit;

namespace PulseCast.App.Tests;

public class MediaFoundationCameraTests
{
    [Fact]
    public void Bgra32Copy_RemovesPositiveRowPaddingAndForcesOpaqueAlpha()
    {
        var source = new byte[]
        {
            1, 2, 3, 0, 4, 5, 6, 0, 99, 99, 99, 99,
            7, 8, 9, 0, 10, 11, 12, 0, 88, 88, 88, 88
        };
        var pin = GCHandle.Alloc(source, GCHandleType.Pinned);
        try
        {
            var frame = MediaFoundationFrameConverter.CopyBgra32(
                pin.AddrOfPinnedObject(), source.Length, stride: 12, width: 2, height: 2);

            Assert.Equal(new byte[]
            {
                1, 2, 3, 255, 4, 5, 6, 255,
                7, 8, 9, 255, 10, 11, 12, 255
            }, frame);
        }
        finally
        {
            pin.Free();
        }
    }

    [Fact]
    public void Bgra32Copy_FlipsBottomUpRowsWhenStrideIsNegative()
    {
        var source = new byte[]
        {
            7, 8, 9, 0, 10, 11, 12, 0, 88, 88, 88, 88,
            1, 2, 3, 0, 4, 5, 6, 0, 99, 99, 99, 99
        };
        var pin = GCHandle.Alloc(source, GCHandleType.Pinned);
        try
        {
            var frame = MediaFoundationFrameConverter.CopyBgra32(
                pin.AddrOfPinnedObject(), source.Length, stride: -12, width: 2, height: 2);

            Assert.Equal(new byte[]
            {
                1, 2, 3, 255, 4, 5, 6, 255,
                7, 8, 9, 255, 10, 11, 12, 255
            }, frame);
        }
        finally
        {
            pin.Free();
        }
    }

    [Fact]
    public void Bgra32Copy_RejectsABufferTooShortForTheReportedFrame()
    {
        var source = new byte[15];
        var pin = GCHandle.Alloc(source, GCHandleType.Pinned);
        try
        {
            Assert.Throws<ArgumentException>(() => MediaFoundationFrameConverter.CopyBgra32(
                pin.AddrOfPinnedObject(), source.Length, stride: 8, width: 2, height: 2));
        }
        finally
        {
            pin.Free();
        }
    }

    [Theory]
    [InlineData(unchecked((int)0x80070005), "Windows privacy settings")]
    [InlineData(unchecked((int)0x80070020), "another app")]
    [InlineData(unchecked((int)0x800700AA), "another app")]
    [InlineData(unchecked((int)0x80070002), "not found")]
    [InlineData(unchecked((int)0x80070490), "not found")]
    [InlineData(unchecked((int)0xC00D36E6), "not found")]
    public void CaptureError_MapsCommonHResultsToPlainNextSteps(int hresult, string expected)
    {
        Assert.Contains(expected, CameraCaptureError.UserMessage(hresult), StringComparison.OrdinalIgnoreCase);
    }
}
