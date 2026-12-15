using System.IO.Pipes;
using PulseCast.App.Capture;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Milestone 2.2: overlays land on the encode pipe canvas, not only the UI.</summary>
public class CapturePipeBridgeLayerOverlayTests
{
    [Fact]
    public async Task VideoPump_AppliesVisibleCameraStubBeforePipeWrite()
    {
        await using var session = new CaptureSession(null, null, null);
        session.Privacy.EnableCapture();

        var layers = new PreviewLayerGraph();
        var cam = layers.AddFromCatalog(PreviewLayerKind.CameraStub);
        cam.X = 0.5f;
        cam.Y = 0.5f;
        cam.Width = 0.5f;
        cam.Height = 0.5f;
        cam.StubB = 11;
        cam.StubG = 22;
        cam.StubR = 33;

        await using var bridge = new CapturePipeBridge(
            session,
            4,
            4,
            frameRate: 1,
            preview: null,
            layers: layers);
        bridge.BeginAccept();

        const string prefix = @"\\.\pipe\";
        using var client = new NamedPipeClientStream(
            ".",
            bridge.VideoPipePath[prefix.Length..],
            PipeDirection.In,
            PipeOptions.Asynchronous);
        await client.ConnectAsync(5_000);

        Assert.True(session.VideoQueue.TryEnqueue(new VideoFrameSample(4, 4, 1, 1, Solid(4, 4, 0, 0, 0))));
        var frame = new byte[4 * 4 * 4];
        var read = await ReadExactAsync(client, frame, TimeSpan.FromSeconds(3));
        Assert.Equal(frame.Length, read);

        var i = ((3 * 4) + 3) * 4;
        Assert.Equal(11, frame[i]);
        Assert.Equal(22, frame[i + 1]);
        Assert.Equal(33, frame[i + 2]);
        Assert.Equal(0, frame[0]);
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
