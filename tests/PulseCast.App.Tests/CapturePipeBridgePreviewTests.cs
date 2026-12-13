using System.IO.Pipes;
using PulseCast.App.Capture;
using Xunit;

namespace PulseCast.App.Tests;

public class CapturePipeBridgePreviewTests
{
    [Fact]
    public async Task ThrowingPreviewSink_DoesNotAbortVideoPump()
    {
        await using var session = new CaptureSession(null, null, null);
        session.Privacy.EnableCapture();

        var preview = new PreviewFrameSlot();
        var throws = 0;
        preview.Changed += () =>
        {
            throws++;
            throw new InvalidOperationException("preview fault");
        };

        // 1 fps keeps the pacer from repeating the first frame into the pipe before the next sample.
        await using var bridge = new CapturePipeBridge(session, 4, 2, frameRate: 1, preview: preview);
        bridge.BeginAccept();

        const string prefix = @"\\.\pipe\";
        Assert.StartsWith(prefix, bridge.VideoPipePath);
        using var client = new NamedPipeClientStream(
            ".",
            bridge.VideoPipePath[prefix.Length..],
            PipeDirection.In,
            PipeOptions.Asynchronous);
        await client.ConnectAsync(5_000);

        var expectedLength = 4 * 2 * 4;
        Assert.True(session.VideoQueue.TryEnqueue(new VideoFrameSample(4, 2, 1, 1, Solid(4, 2, 9, 8, 7))));
        var first = new byte[expectedLength];
        var firstRead = await ReadExactAsync(client, first, TimeSpan.FromSeconds(3));
        Assert.Equal(expectedLength, firstRead);
        Assert.Equal(9, first[0]);
        Assert.True(throws >= 1);

        session.Privacy.PrivacyOff(session.VideoQueue);
        var throwsAfterCover = throws;
        await Task.Delay(40);
        Assert.True(throws > throwsAfterCover, "Privacy cover should notify the preview sink.");

        session.Privacy.EnableCapture();
        Assert.True(session.VideoQueue.TryEnqueue(new VideoFrameSample(4, 2, 2, 1, Solid(4, 2, 4, 5, 6))));
        var second = new byte[expectedLength];
        var secondRead = await ReadExactAsync(client, second, TimeSpan.FromSeconds(3));
        Assert.Equal(expectedLength, secondRead);
        Assert.Equal(4, second[0]);
        Assert.Equal(5, second[1]);
        Assert.Equal(6, second[2]);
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
            // Caller asserts a short read.
        }

        return offset;
    }
}
