using PulseCast.App.Capture;
using Xunit;

namespace PulseCast.App.Tests;

public class BgraScalerCompositionTests
{
    private static byte[] SolidBgra(int w, int h, byte b, byte g, byte r, byte a = 255)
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

    [Fact]
    public void FitLetterbox_PadsWithBlackBars()
    {
        var src = SolidBgra(4, 2, 0, 0, 255);
        var dst = BgraScaler.FitLetterbox(src, 4, 2, 4, 4);
        Assert.Equal(4 * 4 * 4, dst.Length);
        // Top bar should be black (first row).
        Assert.Equal(0, dst[0]);
        Assert.Equal(0, dst[1]);
        Assert.Equal(0, dst[2]);
    }

    [Fact]
    public void FitCrop_FillsWithoutBars()
    {
        var src = SolidBgra(8, 4, 10, 20, 30);
        var dst = BgraScaler.FitCrop(src, 8, 4, 4, 4);
        Assert.Equal(4 * 4 * 4, dst.Length);
        Assert.Equal(10, dst[0]);
        Assert.Equal(20, dst[1]);
        Assert.Equal(30, dst[2]);
    }

    [Fact]
    public void FitScale_StretchesExactSize()
    {
        var src = SolidBgra(2, 2, 1, 2, 3);
        var dst = BgraScaler.FitScale(src, 2, 2, 4, 4);
        Assert.Equal(4 * 4 * 4, dst.Length);
        Assert.Equal(1, dst[0]);
        Assert.Equal(2, dst[1]);
        Assert.Equal(3, dst[2]);
    }

    [Fact]
    public void D3D11FrameCompositor_RecordsComposeTelemetry()
    {
        var compositor = new D3D11FrameCompositor(4, 4, CompositionMode.Letterbox);
        var copies = new CopyAccounting();
        var src = SolidBgra(8, 4, 5, 6, 7);

        var frame = compositor.Compose(src, 8, 4, copies);

        Assert.Equal(4 * 4 * 4, frame.Length);
        Assert.Equal("cpu-bgra-after-d3d11-readback", compositor.BridgePath);
        Assert.True(compositor.Telemetry.ComposeSamples >= 1);
        Assert.True(copies.CpuFormatConversionBytes > 0);
    }
}
