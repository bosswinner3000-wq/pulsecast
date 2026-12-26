using PulseCast.App.Capture;
using PulseCast.App.Tests.Fakes;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>
/// Fake WGC frames drive named layouts through the real session + pipe bridge
/// so Windows CI can exercise M3.1 without a Dell display.
/// </summary>
public class FakeCaptureLayoutPipelineTests
{
    [Fact]
    public async Task ScreenAndCameraLayout_PaintsPipStubOnPipeAndPreview()
    {
        await using var video = new FakeVideoCaptureSource(8, 8, 9, 8, 7, interval: TimeSpan.FromMilliseconds(10));
        await using var session = new CaptureSession(video, null, null);
        await session.StartAsync();

        var preview = new PreviewFrameSlot();
        var layers = new PreviewLayerGraph();
        var layouts = new LayoutSession(layers);
        layouts.Apply(NamedLayoutKind.ScreenAndCamera);
        var camera = Assert.Single(layers.Layers, l => l.Kind == PreviewLayerKind.CameraStub);
        camera.StubB = 50;
        camera.StubG = 51;
        camera.StubR = 52;

        await using var bridge = new CapturePipeBridge(session, 8, 8, frameRate: 30, preview: preview, layers: layers);
        bridge.BeginAccept();
        using var client = PipeTestIo.Connect(bridge.VideoPipePath);

        var frame = new byte[8 * 8 * 4];
        Assert.Equal(frame.Length, await PipeTestIo.ReadExactAsync(client, frame, PipeTestIo.DefaultReadTimeout));
        Assert.Equal(9, frame[0]);
        var pip = SyntheticFrames.LastPixelInsideLayer(8, 8, camera.X, camera.Y, camera.Width, camera.Height);
        Assert.Equal(50, frame[pip]);
        Assert.Equal(51, frame[pip + 1]);
        Assert.Equal(52, frame[pip + 2]);
        var outsidePip = SyntheticFrames.PixelIndex(8, 7, 7);
        Assert.Equal(9, frame[outsidePip]);
        Assert.True(preview.TryGetLatest(out var slot, out _, out _));
        Assert.Equal(frame, slot);
    }

    [Fact]
    public async Task SwitchingToScreen_HidesCameraStubOnLaterFrames()
    {
        await using var video = new FakeVideoCaptureSource(8, 8, 3, 4, 5, interval: TimeSpan.FromMilliseconds(10));
        await using var session = new CaptureSession(video, null, null);
        await session.StartAsync();

        var preview = new PreviewFrameSlot();
        var layers = new PreviewLayerGraph();
        var layouts = new LayoutSession(layers);
        layouts.Apply(NamedLayoutKind.Camera);
        var camera = Assert.Single(layers.Layers, l => l.Kind == PreviewLayerKind.CameraStub);
        camera.StubB = 70;
        camera.StubG = 71;
        camera.StubR = 72;

        await using var bridge = new CapturePipeBridge(session, 8, 8, frameRate: 30, preview: preview, layers: layers);
        bridge.BeginAccept();
        using var client = PipeTestIo.Connect(bridge.VideoPipePath);

        var first = new byte[8 * 8 * 4];
        Assert.Equal(first.Length, await PipeTestIo.ReadExactAsync(client, first, PipeTestIo.DefaultReadTimeout));
        Assert.Equal(70, first[0]);

        layouts.Apply(NamedLayoutKind.Screen);
        var deadline = DateTime.UtcNow.AddSeconds(3);
        byte[]? cleared = null;
        while (DateTime.UtcNow < deadline)
        {
            var next = new byte[8 * 8 * 4];
            var remaining = deadline - DateTime.UtcNow;
            if (remaining <= TimeSpan.Zero)
            {
                break;
            }

            var read = await PipeTestIo.ReadExactAsync(client, next, remaining);
            Assert.Equal(next.Length, read);
            if (next[0] == 3 && next[1] == 4 && next[2] == 5)
            {
                cleared = next;
                break;
            }
        }

        Assert.NotNull(cleared);
        Assert.False(camera.Visible);
        Assert.True(preview.TryGetLatest(out var slot, out _, out _));
        Assert.Equal(3, slot[0]);
    }

    [Fact]
    public async Task PhoneAndCardSources_PaintPlaceholderColorsOnPipe()
    {
        await using var video = new FakeVideoCaptureSource(8, 8, 1, 2, 3, interval: TimeSpan.FromMilliseconds(10));
        await using var session = new CaptureSession(video, null, null);
        await session.StartAsync();

        var preview = new PreviewFrameSlot();
        var layers = new PreviewLayerGraph();
        var phone = layers.AddFromSource(SourceKind.YourPhone);
        phone.X = 0f;
        phone.Y = 0f;
        phone.Width = 0.5f;
        phone.Height = 0.5f;
        phone.StubB = 11;
        phone.StubG = 12;
        phone.StubR = 13;
        var card = layers.AddFromSource(SourceKind.CaptureCard);
        card.X = 0.5f;
        card.Y = 0.5f;
        card.Width = 0.5f;
        card.Height = 0.5f;
        card.StubB = 21;
        card.StubG = 22;
        card.StubR = 23;

        await using var bridge = new CapturePipeBridge(session, 8, 8, frameRate: 30, preview: preview, layers: layers);
        bridge.BeginAccept();
        using var client = PipeTestIo.Connect(bridge.VideoPipePath);

        var frame = new byte[8 * 8 * 4];
        Assert.Equal(frame.Length, await PipeTestIo.ReadExactAsync(client, frame, PipeTestIo.DefaultReadTimeout));
        Assert.Equal(11, frame[0]);
        var cardPixel = SyntheticFrames.PixelIndex(8, 7, 7);
        Assert.Equal(21, frame[cardPixel]);
        Assert.Equal(22, frame[cardPixel + 1]);
        Assert.Equal(23, frame[cardPixel + 2]);
    }

    [Fact]
    public async Task LayoutSwitch_KeepsPortraitPreview_AndPrivacyCover()
    {
        await using var video = new FakeVideoCaptureSource(16, 8, 4, 5, 6, interval: TimeSpan.FromMilliseconds(10));
        await using var session = new CaptureSession(video, null, null);
        await session.StartAsync();

        var preview = new PreviewFrameSlot();
        var layers = new PreviewLayerGraph();
        var layouts = new LayoutSession(layers);
        var vertical = new VerticalCanvas(8, 16) { Enabled = true };
        vertical.SetCrop(0.10f, 0f, 0.10f, 0f);
        var verticalPreview = new PreviewFrameSlot();

        await using var bridge = new CapturePipeBridge(
            session,
            16,
            8,
            frameRate: 30,
            preview: preview,
            layers: layers,
            verticalCanvas: vertical,
            verticalPreview: verticalPreview);
        bridge.BeginAccept();
        using var client = PipeTestIo.Connect(bridge.VideoPipePath);

        var first = new byte[16 * 8 * 4];
        Assert.Equal(first.Length, await PipeTestIo.ReadExactAsync(client, first, PipeTestIo.DefaultReadTimeout));
        await WaitUntilAsync(
            client,
            first.Length,
            TimeSpan.FromSeconds(5),
            () => verticalPreview.TryGetLatest(out _, out _, out _),
            "Portrait preview was not published before the wait deadline.");

        Assert.True(verticalPreview.TryGetLatest(out _, out var pw, out var ph));
        Assert.Equal(8, pw);
        Assert.Equal(16, ph);

        layouts.Apply(NamedLayoutKind.ScreenAndCamera);
        Assert.Equal(0.10f, vertical.CropLeft, 3);
        var cameraId = layers.Layers.Single(l => l.Kind == PreviewLayerKind.CameraStub).Id;
        await WaitUntilAsync(
            client,
            first.Length,
            TimeSpan.FromSeconds(5),
            () => vertical.TryGetPlacement(cameraId, out _),
            "Portrait compose did not create a vertical placement for the camera layout.");

        Assert.Contains(layers.SnapshotVisible(), l => l.Kind == PreviewLayerKind.CameraStub);
        Assert.True(vertical.TryGetPlacement(cameraId, out var placement));
        Assert.True(placement.Width > 0.5f);

        session.PrivacyOff();
        preview.ShowPrivacyCover();
        await WaitUntilAsync(
            client,
            first.Length,
            TimeSpan.FromSeconds(5),
            () => verticalPreview.IsPrivacyCoverVisible,
            "Portrait privacy cover was not applied before the wait deadline.");

        layouts.Apply(NamedLayoutKind.Camera);
        Assert.True(preview.IsPrivacyCoverVisible);
        Assert.True(verticalPreview.IsPrivacyCoverVisible, "Portrait privacy cover was cleared by a layout switch.");
        Assert.False(preview.TryGetLatest(out _, out _, out _));
        Assert.Equal(0.10f, vertical.CropLeft, 3);
    }

    [Fact]
    public async Task ConcurrentLayoutSwitch_DoesNotFaultCompositor()
    {
        var layers = new PreviewLayerGraph();
        var layouts = new LayoutSession(layers);
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        var pump = Task.Run(() =>
        {
            var canvas = new byte[8 * 8 * 4];
            while (!stop.IsCancellationRequested)
            {
                LayerOverlayCompositor.Apply(canvas, 8, 8, layers);
                _ = layers.SnapshotVisiblePaint();
            }
        });

        var kinds = new[] { NamedLayoutKind.Screen, NamedLayoutKind.ScreenAndCamera, NamedLayoutKind.Camera };
        for (var i = 0; i < 40 && !stop.IsCancellationRequested; i++)
        {
            layouts.Apply(kinds[i % kinds.Length]);
        }

        stop.Cancel();
        await pump.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.True(layouts.Current is NamedLayoutKind.Screen or NamedLayoutKind.ScreenAndCamera or NamedLayoutKind.Camera);
    }

    private static async Task WaitUntilAsync(
        Stream client,
        int frameBytes,
        TimeSpan timeout,
        Func<bool> condition,
        string failure)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline && !condition())
        {
            var scratch = new byte[frameBytes];
            var remaining = deadline - DateTime.UtcNow;
            if (remaining <= TimeSpan.Zero)
            {
                break;
            }

            var read = await PipeTestIo.ReadExactAsync(client, scratch, remaining);
            if (read != frameBytes && !condition())
            {
                break;
            }
        }

        Assert.True(condition(), failure);
    }
}
