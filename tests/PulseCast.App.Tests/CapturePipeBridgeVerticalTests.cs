using System.IO.Pipes;
using PulseCast.App.Capture;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Milestone 2.3: bridge composes portrait and counts telemetry when Vertical is on.</summary>
public class CapturePipeBridgeVerticalTests
{
    [Fact]
    public async Task VideoPump_WhenVerticalEnabled_PublishesPortraitAndCountsTelemetry()
    {
        await using var session = new CaptureSession(null, null, null);
        session.Privacy.EnableCapture();

        var layers = new PreviewLayerGraph();
        var vertical = new VerticalCanvas(4, 8) { Enabled = true };
        var verticalPreview = new PreviewFrameSlot();

        await using var bridge = new CapturePipeBridge(
            session,
            8,
            4,
            frameRate: 1,
            preview: null,
            layers: layers,
            verticalCanvas: vertical,
            verticalPreview: verticalPreview);
        bridge.BeginAccept();

        const string prefix = @"\\.\pipe\";
        using var client = new NamedPipeClientStream(
            ".",
            bridge.VideoPipePath[prefix.Length..],
            PipeDirection.In,
            PipeOptions.Asynchronous);
        await client.ConnectAsync(5_000);

        Assert.True(session.VideoQueue.TryEnqueue(new VideoFrameSample(8, 4, 1, 1, Solid(8, 4, 5, 6, 7))));
        var frame = new byte[8 * 4 * 4];
        var read = await ReadExactAsync(client, frame, TimeSpan.FromSeconds(3));
        Assert.Equal(frame.Length, read);

        // Wait briefly for the vertical publish (same pump tick as the pipe write path's compose).
        var deadline = DateTime.UtcNow.AddSeconds(2);
        while (DateTime.UtcNow < deadline && bridge.Compositor.Telemetry.VerticalCanvasFrames < 1)
        {
            await Task.Delay(20);
        }

        Assert.True(bridge.Compositor.Telemetry.VerticalCanvasFrames >= 1);
        Assert.True(verticalPreview.TryGetLatest(out var portrait, out var w, out var h));
        Assert.Equal(4, w);
        Assert.Equal(8, h);
        Assert.Equal(4 * 8 * 4, portrait.Length);
    }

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

    private static async Task<int> ReadExactAsync(Stream stream, byte[] buffer, TimeSpan timeout)
    {
        using var cts = new CancellationTokenSource(timeout);
        var offset = 0;
        try
        {
            while (offset < buffer.Length)
            {
                var n = await stream.ReadAsync(buffer.AsMemory(offset, buffer.Length - offset), cts.Token);
                if (n == 0)
                {
                    break;
                }

                offset += n;
            }
        }
        catch (OperationCanceledException)
        {
        }

        return offset;
    }
}
