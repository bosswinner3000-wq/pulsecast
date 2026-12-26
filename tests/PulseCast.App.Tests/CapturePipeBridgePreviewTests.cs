using PulseCast.App.Capture;
using PulseCast.App.Tests.Fakes;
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
            Interlocked.Increment(ref throws);
            throw new InvalidOperationException("preview fault");
        };

        // 1 fps keeps the pacer from repeating the first frame into the pipe before the next sample.
        await using var bridge = new CapturePipeBridge(session, 4, 2, frameRate: 1, preview: preview);
        bridge.BeginAccept();

        const string prefix = @"\\.\pipe\";
        Assert.StartsWith(prefix, bridge.VideoPipePath);
        using var client = PipeTestIo.Connect(bridge.VideoPipePath);

        var expectedLength = 4 * 2 * 4;
        Assert.True(session.VideoQueue.TryEnqueue(new VideoFrameSample(4, 2, 1, 1, Solid(4, 2, 9, 8, 7))));
        var first = new byte[expectedLength];
        var firstRead = await PipeTestIo.ReadExactAsync(client, first, TimeSpan.FromSeconds(3));
        Assert.Equal(expectedLength, firstRead);
        Assert.Equal(9, first[0]);
        Assert.True(Volatile.Read(ref throws) >= 1);

        session.Privacy.PrivacyOff(session.VideoQueue);
        var throwsAfterCover = Volatile.Read(ref throws);
        var scratch = new byte[expectedLength];
        var coverDeadline = DateTime.UtcNow.AddSeconds(2);
        while (DateTime.UtcNow < coverDeadline && Volatile.Read(ref throws) <= throwsAfterCover)
        {
            // The pump republishes the last frame on the 1 fps clock. If that write
            // is waiting for a reader, the pump cannot observe Privacy off until the
            // client drains the pipe.
            await PipeTestIo.ReadExactAsync(client, scratch, TimeSpan.FromMilliseconds(40));
        }

        Assert.True(Volatile.Read(ref throws) > throwsAfterCover, "Privacy cover should notify the preview sink.");
        await PipeTestIo.ReadExactAsync(client, scratch, TimeSpan.FromMilliseconds(50));

        session.Privacy.EnableCapture();
        Assert.True(session.VideoQueue.TryEnqueue(new VideoFrameSample(4, 2, 2, 1, Solid(4, 2, 4, 5, 6))));
        var second = new byte[expectedLength];
        // 1 fps plus leftover cover frames can exceed a 5 s resume wait on a busy runner.
        // Keep each pipe read on a fixed timeout so a shrinking remainder cannot leave a
        // pending overlapped read that swallows the resumed sample.
        var resumeDeadline = DateTime.UtcNow.AddSeconds(8);
        var sawResumed = false;
        while (DateTime.UtcNow < resumeDeadline)
        {
            var secondRead = await PipeTestIo.ReadExactAsync(client, second, TimeSpan.FromSeconds(1));
            if (secondRead == expectedLength && second[0] == 4 && second[1] == 5 && second[2] == 6)
            {
                sawResumed = true;
                break;
            }
        }

        Assert.True(sawResumed, "Capture pump should publish the resumed frame after privacy-off.");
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
}
