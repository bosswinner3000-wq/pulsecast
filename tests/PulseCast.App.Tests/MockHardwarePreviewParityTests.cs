using PulseCast.App.Capture;
using PulseCast.App.Tests.Fakes;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>
/// Milestone 2.1 mock receiver-parity: patterned fake-capture frames must match
/// the landscape preview slot and the bytes written to the capture pipe.
/// </summary>
public class MockHardwarePreviewParityTests
{
    [Fact]
    public async Task PatternedFrame_PreviewSlotMatchesPipePixels()
    {
        await using var session = new CaptureSession(null, null, null);
        session.Privacy.EnableCapture();

        var preview = new PreviewFrameSlot();
        await using var bridge = new CapturePipeBridge(session, 16, 8, frameRate: 1, preview: preview);
        bridge.BeginAccept();
        using var client = PipeTestIo.Connect(bridge.VideoPipePath);

        var source = SyntheticFrames.Patterned(16, 8);
        Assert.True(session.VideoQueue.TryEnqueue(new VideoFrameSample(16, 8, 1, 1, source)));
        var pipe = new byte[16 * 8 * 4];
        Assert.Equal(pipe.Length, await PipeTestIo.ReadExactAsync(client, pipe, PipeTestIo.DefaultReadTimeout));

        Assert.True(preview.TryGetLatest(out var slot, out var w, out var h));
        Assert.Equal(16, w);
        Assert.Equal(8, h);
        Assert.Equal(pipe, slot);
        Assert.Equal(source, pipe);
        Assert.NotEqual(pipe[0], pipe[SyntheticFrames.PixelIndex(16, 15, 7)]);
    }

    [Fact]
    public async Task FakeCaptureSource_PatternedFrames_StayPixelIdenticalOnPreviewAndPipe()
    {
        var patterned = SyntheticFrames.Patterned(16, 8);
        await using var video = new FakeVideoCaptureSource(16, 8, patterned, interval: TimeSpan.FromMilliseconds(10));
        await using var session = new CaptureSession(video, null, null);
        await session.StartAsync();

        var preview = new PreviewFrameSlot();
        await using var bridge = new CapturePipeBridge(session, 16, 8, frameRate: 30, preview: preview);
        bridge.BeginAccept();
        using var client = PipeTestIo.Connect(bridge.VideoPipePath);

        var pipe = new byte[16 * 8 * 4];
        Assert.Equal(pipe.Length, await PipeTestIo.ReadExactAsync(client, pipe, PipeTestIo.DefaultReadTimeout));
        Assert.True(preview.TryGetLatest(out var slot, out var w, out var h));
        Assert.Equal(16, w);
        Assert.Equal(8, h);
        Assert.Equal(pipe, slot);
        Assert.Equal(patterned, pipe);
        Assert.True(video.FramesEmitted >= 1);
    }

    [Fact]
    public async Task LetterboxedPattern_PreviewStillMatchesReceiverPipe()
    {
        await using var session = new CaptureSession(null, null, null);
        session.Privacy.EnableCapture();

        var preview = new PreviewFrameSlot();
        await using var bridge = new CapturePipeBridge(
            session,
            8,
            8,
            frameRate: 1,
            compositionMode: CompositionMode.Letterbox,
            preview: preview);
        bridge.BeginAccept();
        using var client = PipeTestIo.Connect(bridge.VideoPipePath);

        var source = SyntheticFrames.Patterned(8, 4);
        Assert.True(session.VideoQueue.TryEnqueue(new VideoFrameSample(8, 4, 1, 1, source)));
        var pipe = new byte[8 * 8 * 4];
        Assert.Equal(pipe.Length, await PipeTestIo.ReadExactAsync(client, pipe, PipeTestIo.DefaultReadTimeout));

        Assert.True(preview.TryGetLatest(out var slot, out _, out _));
        Assert.Equal(pipe, slot);
        Assert.Equal(0, pipe[0]);
        var mid = SyntheticFrames.Pixel(pipe, 8, 3, 3);
        var expected = SyntheticFrames.Pixel(source, 8, 3, 1);
        Assert.Equal(expected.B, mid.B);
        Assert.Equal(expected.G, mid.G);
        Assert.Equal(expected.R, mid.R);
    }
}
