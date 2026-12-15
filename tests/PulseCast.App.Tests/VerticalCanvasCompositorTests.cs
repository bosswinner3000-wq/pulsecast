using PulseCast.App.Capture;
using Xunit;

namespace PulseCast.App.Tests;

public class VerticalCanvasCompositorTests
{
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

    [Fact]
    public void Compose_ProducesPortraitSize_AndRecordsTelemetry()
    {
        var telemetry = new PipelineTelemetry();
        var vertical = new VerticalCanvas(4, 8) { Enabled = true };
        var layers = new PreviewLayerGraph();
        var landscape = Solid(8, 4, 10, 20, 30);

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

        // Portrait layout: bottom-right quadrant, not the landscape top-left.
        vertical.SetPlacement(cam.Id, new VerticalLayerPlacement
        {
            X = 0.5f,
            Y = 0.5f,
            Width = 0.5f,
            Height = 0.5f
        });

        var landscape = Solid(8, 4, 0, 0, 0);
        var portrait = VerticalCanvasCompositor.Compose(landscape, 8, 4, layers, vertical);

        // Bottom-right corner of portrait should see the stub.
        var i = ((15 * 8) + 7) * 4;
        Assert.Equal(11, portrait[i]);
        Assert.Equal(22, portrait[i + 1]);
        Assert.Equal(33, portrait[i + 2]);

        // Top-left of portrait should remain black (landscape layer geometry ignored).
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
        var landscape = Solid(8, 4, 1, 2, 3);

        var portrait = VerticalCanvasCompositor.Compose(landscape, 8, 4, layers, vertical, telemetry);
        Assert.Empty(portrait);
        Assert.Equal(0, telemetry.VerticalCanvasFrames);
    }
}
