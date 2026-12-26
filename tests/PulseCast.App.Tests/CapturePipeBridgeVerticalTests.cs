using PulseCast.App.Capture;
using PulseCast.App.Tests.Fakes;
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

        using var client = PipeTestIo.Connect(bridge.VideoPipePath);
        Assert.True(session.VideoQueue.TryEnqueue(new VideoFrameSample(8, 4, 1, 1, SyntheticFrames.Solid(8, 4, 5, 6, 7))));
        var frame = new byte[8 * 4 * 4];
        Assert.Equal(frame.Length, await PipeTestIo.ReadExactAsync(client, frame, PipeTestIo.DefaultReadTimeout));

        await WaitForVerticalAsync(bridge, verticalPreview);

        Assert.True(bridge.Compositor.Telemetry.VerticalCanvasFrames >= 1);
        Assert.True(verticalPreview.TryGetLatest(out var portrait, out var w, out var h));
        Assert.Equal(4, w);
        Assert.Equal(8, h);
        Assert.Equal(4 * 8 * 4, portrait.Length);
        Assert.Equal(8, bridge.VideoWidth);
        Assert.Equal(4, bridge.VideoHeight);
    }

    [Fact]
    public async Task VideoPump_LandscapePipeStaysSixteenByNine_WhileVerticalPreviewIsPortrait()
    {
        await using var session = new CaptureSession(null, null, null);
        session.Privacy.EnableCapture();

        var preview = new PreviewFrameSlot();
        var layers = new PreviewLayerGraph();
        var vertical = new VerticalCanvas(18, 32) { Enabled = true };
        var verticalPreview = new PreviewFrameSlot();

        await using var bridge = new CapturePipeBridge(
            session,
            32,
            18,
            frameRate: 1,
            preview: preview,
            layers: layers,
            verticalCanvas: vertical,
            verticalPreview: verticalPreview);
        bridge.BeginAccept();

        using var client = PipeTestIo.Connect(bridge.VideoPipePath);
        Assert.True(session.VideoQueue.TryEnqueue(
            new VideoFrameSample(32, 18, 1, 1, SyntheticFrames.Solid(32, 18, 4, 5, 6))));
        var pipe = new byte[32 * 18 * 4];
        Assert.Equal(pipe.Length, await PipeTestIo.ReadExactAsync(client, pipe, PipeTestIo.DefaultReadTimeout));

        Assert.True(preview.TryGetLatest(out var landscape, out var lw, out var lh));
        Assert.Equal(32, lw);
        Assert.Equal(18, lh);
        Assert.Equal(pipe, landscape);

        await WaitForVerticalAsync(bridge, verticalPreview);
        Assert.True(verticalPreview.TryGetLatest(out var portrait, out var pw, out var ph));
        Assert.Equal(18, pw);
        Assert.Equal(32, ph);
        Assert.NotEqual(lw, pw);
        Assert.NotEqual(lh, ph);
        Assert.True(pw < ph);
        Assert.True(lw > lh);
    }

    [Fact]
    public async Task VideoPump_VerticalPreviewMatchesCompositor_FromBaseBeforeLandscapeOverlays()
    {
        await using var session = new CaptureSession(null, null, null);
        session.Privacy.EnableCapture();

        var preview = new PreviewFrameSlot();
        var layers = new PreviewLayerGraph();
        var cam = layers.AddFromCatalog(PreviewLayerKind.CameraStub);
        cam.X = 0f;
        cam.Y = 0f;
        cam.Width = 0.25f;
        cam.Height = 0.25f;
        cam.StubB = 11;
        cam.StubG = 22;
        cam.StubR = 33;

        var vertical = new VerticalCanvas(8, 16) { Enabled = true };
        vertical.SetPlacement(cam.Id, new VerticalLayerPlacement
        {
            X = 0.5f,
            Y = 0.5f,
            Width = 0.5f,
            Height = 0.5f
        });
        var verticalPreview = new PreviewFrameSlot();

        await using var bridge = new CapturePipeBridge(
            session,
            8,
            4,
            frameRate: 1,
            preview: preview,
            layers: layers,
            verticalCanvas: vertical,
            verticalPreview: verticalPreview);
        bridge.BeginAccept();

        var source = SyntheticFrames.Solid(8, 4, 1, 2, 3);
        using var client = PipeTestIo.Connect(bridge.VideoPipePath);
        Assert.True(session.VideoQueue.TryEnqueue(new VideoFrameSample(8, 4, 1, 1, source)));
        var pipe = new byte[8 * 4 * 4];
        Assert.Equal(pipe.Length, await PipeTestIo.ReadExactAsync(client, pipe, PipeTestIo.DefaultReadTimeout));

        Assert.True(preview.TryGetLatest(out var landscape, out _, out _));
        Assert.Equal(pipe, landscape);
        Assert.Equal(11, pipe[SyntheticFrames.PixelIndex(8, 0, 0)]);

        await WaitForVerticalAsync(bridge, verticalPreview);
        Assert.True(verticalPreview.TryGetLatest(out var portrait, out var w, out var h));

        var expected = VerticalCanvasCompositor.Compose(
            SyntheticFrames.Solid(8, 4, 1, 2, 3),
            8,
            4,
            layers,
            vertical);
        Assert.Equal(8, w);
        Assert.Equal(16, h);
        Assert.Equal(expected, portrait);

        var portraitCorner = SyntheticFrames.PixelIndex(8, 7, 15);
        Assert.Equal(11, portrait[portraitCorner]);
        Assert.Equal(1, portrait[0]);
    }

    [Fact]
    public async Task VideoPump_LetterboxBarsStayOnLandscapePipe_WhenVerticalIsOn()
    {
        await using var session = new CaptureSession(null, null, null);
        session.Privacy.EnableCapture();

        var layers = new PreviewLayerGraph();
        var vertical = new VerticalCanvas(4, 8) { Enabled = true };
        var verticalPreview = new PreviewFrameSlot();

        await using var bridge = new CapturePipeBridge(
            session,
            4,
            4,
            frameRate: 1,
            compositionMode: CompositionMode.Letterbox,
            preview: null,
            layers: layers,
            verticalCanvas: vertical,
            verticalPreview: verticalPreview);
        bridge.BeginAccept();

        using var client = PipeTestIo.Connect(bridge.VideoPipePath);
        Assert.True(session.VideoQueue.TryEnqueue(
            new VideoFrameSample(4, 2, 1, 1, SyntheticFrames.Solid(4, 2, 10, 11, 12))));
        var pipe = new byte[4 * 4 * 4];
        Assert.Equal(pipe.Length, await PipeTestIo.ReadExactAsync(client, pipe, PipeTestIo.DefaultReadTimeout));
        Assert.Equal(0, pipe[0]);
        Assert.Equal(10, SyntheticFrames.Pixel(pipe, 4, 0, 1).B);

        await WaitForVerticalAsync(bridge, verticalPreview);
        Assert.True(verticalPreview.TryGetLatest(out var portrait, out var w, out var h));
        Assert.Equal(4, w);
        Assert.Equal(8, h);
        Assert.Equal(4 * 8 * 4, portrait.Length);
    }

    [Fact]
    public async Task VideoPump_WhenVerticalDisabled_DoesNotPublishPortrait()
    {
        await using var session = new CaptureSession(null, null, null);
        session.Privacy.EnableCapture();

        var layers = new PreviewLayerGraph();
        var vertical = new VerticalCanvas(4, 8) { Enabled = false };
        var verticalPreview = new PreviewFrameSlot();

        await using var bridge = new CapturePipeBridge(
            session,
            8,
            4,
            frameRate: 1,
            layers: layers,
            verticalCanvas: vertical,
            verticalPreview: verticalPreview);
        bridge.BeginAccept();

        using var client = PipeTestIo.Connect(bridge.VideoPipePath);
        Assert.True(session.VideoQueue.TryEnqueue(new VideoFrameSample(8, 4, 1, 1, SyntheticFrames.Solid(8, 4, 5, 6, 7))));
        var frame = new byte[8 * 4 * 4];
        Assert.Equal(frame.Length, await PipeTestIo.ReadExactAsync(client, frame, PipeTestIo.DefaultReadTimeout));
        await Task.Delay(40);

        Assert.Equal(0, bridge.Compositor.Telemetry.VerticalCanvasFrames);
        Assert.False(verticalPreview.TryGetLatest(out _, out _, out _));
    }

    [Fact]
    public async Task VideoPump_PrivacyOff_CoversVerticalPreview()
    {
        await using var session = new CaptureSession(null, null, null);
        session.Privacy.EnableCapture();

        var preview = new PreviewFrameSlot();
        var layers = new PreviewLayerGraph();
        var vertical = new VerticalCanvas(4, 8) { Enabled = true };
        var verticalPreview = new PreviewFrameSlot();

        await using var bridge = new CapturePipeBridge(
            session,
            8,
            4,
            frameRate: 1,
            preview: preview,
            layers: layers,
            verticalCanvas: vertical,
            verticalPreview: verticalPreview);
        bridge.BeginAccept();

        using var client = PipeTestIo.Connect(bridge.VideoPipePath);
        Assert.True(session.VideoQueue.TryEnqueue(new VideoFrameSample(8, 4, 1, 1, SyntheticFrames.Solid(8, 4, 5, 6, 7))));
        var frame = new byte[8 * 4 * 4];
        Assert.Equal(frame.Length, await PipeTestIo.ReadExactAsync(client, frame, PipeTestIo.DefaultReadTimeout));
        await WaitForVerticalAsync(bridge, verticalPreview);

        session.Privacy.PrivacyOff(session.VideoQueue);
        preview.ShowPrivacyCover();
        var coverDeadline = DateTime.UtcNow.AddSeconds(2);
        while (DateTime.UtcNow < coverDeadline && !verticalPreview.IsPrivacyCoverVisible)
        {
            await Task.Delay(20);
        }

        Assert.True(preview.IsPrivacyCoverVisible);
        Assert.True(verticalPreview.IsPrivacyCoverVisible, "Portrait privacy cover was not applied before the wait deadline.");
        Assert.False(verticalPreview.TryGetLatest(out _, out _, out _));
    }

    [Fact]
    public async Task StopAsync_CompletesWhenAudioClientNeverConnects()
    {
        await using var session = new CaptureSession(null, null, null);
        session.Privacy.EnableCapture();

        await using var bridge = new CapturePipeBridge(session, 8, 4, frameRate: 1);
        bridge.BeginAccept();
        using var client = PipeTestIo.Connect(bridge.VideoPipePath);
        Assert.True(session.VideoQueue.TryEnqueue(new VideoFrameSample(8, 4, 1, 1, SyntheticFrames.Solid(8, 4, 5, 6, 7))));
        var frame = new byte[8 * 4 * 4];
        Assert.Equal(frame.Length, await PipeTestIo.ReadExactAsync(client, frame, PipeTestIo.DefaultReadTimeout));

        var stop = bridge.StopAsync();
        var finished = await Task.WhenAny(stop, Task.Delay(TimeSpan.FromSeconds(5)));
        Assert.True(ReferenceEquals(finished, stop), "CapturePipeBridge.StopAsync hung with no audio client connected.");
        await stop;
    }

    [Fact]
    public async Task StopAsync_PublishVertical_CompletesWhenVerticalClientsNeverConnect()
    {
        await using var session = new CaptureSession(null, null, null);
        session.Privacy.EnableCapture();

        var layers = new PreviewLayerGraph();
        var vertical = new VerticalCanvas(4, 8) { Enabled = true };
        await using var bridge = new CapturePipeBridge(
            session,
            8,
            4,
            frameRate: 1,
            layers: layers,
            verticalCanvas: vertical,
            verticalPreview: new PreviewFrameSlot(),
            publishVertical: true);
        bridge.BeginAccept();

        Assert.True(bridge.PublishesVertical);
        Assert.False(string.IsNullOrWhiteSpace(bridge.VerticalVideoPipePath));
        Assert.False(string.IsNullOrWhiteSpace(bridge.VerticalAudioPipePath));

        var stop = bridge.StopAsync();
        var finished = await Task.WhenAny(stop, Task.Delay(TimeSpan.FromSeconds(5)));
        Assert.True(
            ReferenceEquals(finished, stop),
            "CapturePipeBridge.StopAsync hung with publishVertical and no vertical clients connected.");
        await stop;

        Assert.ThrowsAny<Exception>(() => PipeTestIo.Connect(bridge.VerticalVideoPipePath!, timeoutMs: 400));
        Assert.ThrowsAny<Exception>(() => PipeTestIo.Connect(bridge.VerticalAudioPipePath!, timeoutMs: 400));
    }

    [Fact]
    public async Task StopAsync_CompletesWhenNoPipeClientConnects()
    {
        await using var session = new CaptureSession(null, null, null);
        session.Privacy.EnableCapture();

        await using var bridge = new CapturePipeBridge(session, 8, 4, frameRate: 1);
        bridge.BeginAccept();

        var stop = bridge.StopAsync();
        var finished = await Task.WhenAny(stop, Task.Delay(TimeSpan.FromSeconds(5)));
        Assert.True(ReferenceEquals(finished, stop), "CapturePipeBridge.StopAsync hung with no pipe clients connected.");
        await stop;
    }

    [Fact]
    public async Task VideoPump_ThrowingVerticalPreviewSink_DoesNotAbortLandscapePipe()
    {
        await using var session = new CaptureSession(null, null, null);
        session.Privacy.EnableCapture();

        var layers = new PreviewLayerGraph();
        var vertical = new VerticalCanvas(4, 8) { Enabled = true };
        var verticalPreview = new PreviewFrameSlot();
        var throws = 0;
        verticalPreview.Changed += () =>
        {
            throws++;
            throw new InvalidOperationException("vertical preview fault");
        };

        await using var bridge = new CapturePipeBridge(
            session,
            8,
            4,
            frameRate: 1,
            layers: layers,
            verticalCanvas: vertical,
            verticalPreview: verticalPreview);
        bridge.BeginAccept();

        using var client = PipeTestIo.Connect(bridge.VideoPipePath);
        Assert.True(session.VideoQueue.TryEnqueue(new VideoFrameSample(8, 4, 1, 1, SyntheticFrames.Solid(8, 4, 5, 6, 7))));
        var frame = new byte[8 * 4 * 4];
        Assert.Equal(frame.Length, await PipeTestIo.ReadExactAsync(client, frame, PipeTestIo.DefaultReadTimeout));
        Assert.True(throws >= 1);
        Assert.Equal(5, frame[0]);
    }

    private static async Task WaitForVerticalAsync(CapturePipeBridge bridge, PreviewFrameSlot verticalPreview)
    {
        var deadline = DateTime.UtcNow.AddSeconds(2);
        while (DateTime.UtcNow < deadline
               && (bridge.Compositor.Telemetry.VerticalCanvasFrames < 1
                   || !verticalPreview.TryGetLatest(out _, out _, out _)))
        {
            await Task.Delay(20);
        }
    }
}
