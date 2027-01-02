using PulseCast.App.Capture;
using PulseCast.App.Tests.Fakes;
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

        using var client = PipeTestIo.Connect(bridge.VideoPipePath);
        Assert.True(session.VideoQueue.TryEnqueue(new VideoFrameSample(4, 4, 1, 1, SyntheticFrames.Solid(4, 4, 0, 0, 0))));
        var frame = new byte[4 * 4 * 4];
        var read = await PipeTestIo.ReadExactAsync(client, frame, PipeTestIo.DefaultReadTimeout);
        Assert.Equal(frame.Length, read);

        var i = SyntheticFrames.PixelIndex(4, 3, 3);
        Assert.Equal(11, frame[i]);
        Assert.Equal(22, frame[i + 1]);
        Assert.Equal(33, frame[i + 2]);
        Assert.Equal(0, frame[0]);
    }

    [Fact]
    public async Task VideoPump_PreviewSlotMatchesPipePixels_IncludingOverlay()
    {
        await using var session = new CaptureSession(null, null, null);
        session.Privacy.EnableCapture();

        var preview = new PreviewFrameSlot();
        var layers = new PreviewLayerGraph();
        var cam = layers.AddFromCatalog(PreviewLayerKind.CameraStub);
        cam.X = 0.5f;
        cam.Y = 0.5f;
        cam.Width = 0.5f;
        cam.Height = 0.5f;
        cam.StubB = 41;
        cam.StubG = 42;
        cam.StubR = 43;

        await using var bridge = new CapturePipeBridge(session, 4, 4, frameRate: 1, preview: preview, layers: layers);
        bridge.BeginAccept();

        using var client = PipeTestIo.Connect(bridge.VideoPipePath);
        Assert.True(session.VideoQueue.TryEnqueue(new VideoFrameSample(4, 4, 1, 1, SyntheticFrames.Solid(4, 4, 5, 6, 7))));
        var pipe = new byte[4 * 4 * 4];
        Assert.Equal(pipe.Length, await PipeTestIo.ReadExactAsync(client, pipe, PipeTestIo.DefaultReadTimeout));

        Assert.True(preview.TryGetLatest(out var slot, out var w, out var h));
        Assert.Equal(4, w);
        Assert.Equal(4, h);
        Assert.Equal(pipe, slot);
        Assert.Equal(5, pipe[0]);
        var i = SyntheticFrames.PixelIndex(4, 3, 3);
        Assert.Equal(41, pipe[i]);
        Assert.Equal(42, pipe[i + 1]);
        Assert.Equal(43, pipe[i + 2]);
    }

    [Fact]
    public async Task VideoPump_HiddenLayer_DoesNotChangePipeOrPreview()
    {
        await using var session = new CaptureSession(null, null, null);
        session.Privacy.EnableCapture();

        var preview = new PreviewFrameSlot();
        var layers = new PreviewLayerGraph();
        var cam = layers.AddFromCatalog(PreviewLayerKind.CameraStub);
        cam.Visible = false;
        cam.X = 0f;
        cam.Y = 0f;
        cam.Width = 1f;
        cam.Height = 1f;
        cam.StubB = 255;
        cam.StubG = 0;
        cam.StubR = 0;

        await using var bridge = new CapturePipeBridge(session, 4, 2, frameRate: 1, preview: preview, layers: layers);
        bridge.BeginAccept();

        using var client = PipeTestIo.Connect(bridge.VideoPipePath);
        Assert.True(session.VideoQueue.TryEnqueue(new VideoFrameSample(4, 2, 1, 1, SyntheticFrames.Solid(4, 2, 9, 8, 7))));
        var pipe = new byte[4 * 2 * 4];
        Assert.Equal(pipe.Length, await PipeTestIo.ReadExactAsync(client, pipe, PipeTestIo.DefaultReadTimeout));
        Assert.Equal(9, pipe[0]);
        Assert.Equal(8, pipe[1]);
        Assert.Equal(7, pipe[2]);
        Assert.True(preview.TryGetLatest(out var slot, out _, out _));
        Assert.Equal(pipe, slot);
    }

    [Fact]
    public async Task VideoPump_PrivacyOff_CoversPreviewAndStopsPublishingOverlays()
    {
        await using var session = new CaptureSession(null, null, null);
        session.Privacy.EnableCapture();

        var preview = new PreviewFrameSlot();
        var layers = new PreviewLayerGraph();
        var cam = layers.AddFromCatalog(PreviewLayerKind.CameraStub);
        cam.X = 0f;
        cam.Y = 0f;
        cam.Width = 1f;
        cam.Height = 1f;
        cam.StubB = 1;
        cam.StubG = 2;
        cam.StubR = 3;

        await using var bridge = new CapturePipeBridge(session, 4, 2, frameRate: 1, preview: preview, layers: layers);
        bridge.BeginAccept();

        using var client = PipeTestIo.Connect(bridge.VideoPipePath);
        Assert.True(session.VideoQueue.TryEnqueue(new VideoFrameSample(4, 2, 1, 1, SyntheticFrames.Solid(4, 2, 9, 8, 7))));
        var first = new byte[4 * 2 * 4];
        Assert.Equal(first.Length, await PipeTestIo.ReadExactAsync(client, first, PipeTestIo.DefaultReadTimeout));
        Assert.Equal(1, first[0]);

        session.Privacy.PrivacyOff(session.VideoQueue);
        preview.ShowPrivacyCover();
        await Task.Delay(40);
        Assert.True(preview.IsPrivacyCoverVisible);
        Assert.False(preview.TryGetLatest(out _, out _, out _));

        // Resume first: while privacy is off, the pump may cover the preview again.
        session.Privacy.EnableCapture();
        preview.ClearPrivacyCover();
        Assert.True(session.VideoQueue.TryEnqueue(new VideoFrameSample(4, 2, 2, 1, SyntheticFrames.Solid(4, 2, 4, 5, 6))));
        var second = new byte[4 * 2 * 4];
        Assert.Equal(second.Length, await PipeTestIo.ReadExactAsync(client, second, PipeTestIo.DefaultReadTimeout));
        Assert.Equal(1, second[0]);
        Assert.True(preview.TryGetLatest(out var slot, out _, out _));
        Assert.Equal(second, slot);
    }

    [Fact]
    public async Task VideoPump_ThrowingPreviewSink_DoesNotAbortOverlayPipe()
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

        var layers = new PreviewLayerGraph();
        var cam = layers.AddFromCatalog(PreviewLayerKind.CameraStub);
        cam.X = 0.5f;
        cam.Y = 0.5f;
        cam.Width = 0.5f;
        cam.Height = 0.5f;
        cam.StubB = 70;
        cam.StubG = 71;
        cam.StubR = 72;

        await using var bridge = new CapturePipeBridge(session, 4, 4, frameRate: 1, preview: preview, layers: layers);
        bridge.BeginAccept();

        using var client = PipeTestIo.Connect(bridge.VideoPipePath);
        Assert.True(session.VideoQueue.TryEnqueue(new VideoFrameSample(4, 4, 1, 1, SyntheticFrames.Solid(4, 4, 0, 0, 0))));
        var frame = new byte[4 * 4 * 4];
        Assert.Equal(frame.Length, await PipeTestIo.ReadExactAsync(client, frame, PipeTestIo.DefaultReadTimeout));
        Assert.True(throws >= 1);
        var i = SyntheticFrames.PixelIndex(4, 3, 3);
        Assert.Equal(70, frame[i]);
        Assert.Equal(71, frame[i + 1]);
        Assert.Equal(72, frame[i + 2]);
    }

    [Fact]
    public async Task VideoPump_LetterboxThenOverlay_KeepsBarsAndRecordsCompose()
    {
        await using var session = new CaptureSession(null, null, null);
        session.Privacy.EnableCapture();

        var layers = new PreviewLayerGraph();
        var cam = layers.AddFromCatalog(PreviewLayerKind.CameraStub);
        cam.X = 0.75f;
        cam.Y = 0.75f;
        cam.Width = 0.25f;
        cam.Height = 0.25f;
        cam.StubB = 3;
        cam.StubG = 4;
        cam.StubR = 5;

        await using var bridge = new CapturePipeBridge(
            session,
            4,
            4,
            frameRate: 1,
            compositionMode: CompositionMode.Letterbox,
            preview: null,
            layers: layers);
        bridge.BeginAccept();

        using var client = PipeTestIo.Connect(bridge.VideoPipePath);
        Assert.True(session.VideoQueue.TryEnqueue(new VideoFrameSample(4, 2, 1, 1, SyntheticFrames.Solid(4, 2, 10, 11, 12))));
        var frame = new byte[4 * 4 * 4];
        Assert.Equal(frame.Length, await PipeTestIo.ReadExactAsync(client, frame, PipeTestIo.DefaultReadTimeout));
        Assert.Equal(0, frame[0]);
        var i = SyntheticFrames.PixelIndex(4, 3, 3);
        Assert.Equal(3, frame[i]);
        Assert.Equal(4, frame[i + 1]);
        Assert.Equal(5, frame[i + 2]);
        Assert.True(bridge.Compositor.Telemetry.ComposeSamples >= 1);
    }
}
