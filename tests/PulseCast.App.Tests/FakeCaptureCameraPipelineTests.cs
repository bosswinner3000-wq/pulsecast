using PulseCast.App.Capture;
using PulseCast.App.Capture.Camera;
using PulseCast.App.Tests.Fakes;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>
/// Fake WGC + simulated camera frames through the real pipe bridge so Windows CI
/// can exercise M3.2 compositing with M3.1 layouts and the M2.3 portrait canvas.
/// </summary>
public class FakeCaptureCameraPipelineTests
{
    [Fact(Timeout = 20000)]
    public async Task BoundCameraFrames_PaintOnEncodePipeAndPreview()
    {
        await using var video = new FakeVideoCaptureSource(8, 8, 9, 8, 7, interval: TimeSpan.FromMilliseconds(10));
        await using var session = new CaptureSession(video, null, null);
        await session.StartAsync();

        var enumerator = new SimulatedCameraDeviceEnumerator();
        enumerator.Add(SmallDevice("sim-cam", "Acme UVC", CameraDeviceKind.Webcam));
        using var hub = new CameraDeviceHub(enumerator, new SimulatedCameraHotPlugWatcher());
        var preview = new PreviewFrameSlot();
        var layers = new PreviewLayerGraph();
        var layouts = new LayoutSession(layers, hub);
        layouts.Apply(NamedLayoutKind.ScreenAndCamera);
        var camera = Assert.Single(layers.Layers, l => l.Kind == PreviewLayerKind.CameraStub);

        var factory = new FakeCameraCaptureSourceFactory(50, 51, 52);
        await using var pump = new CameraLayerCapturePump(layers, hub, factory);
        await pump.StartAsync(session.Privacy, session.Copies);

        await using var bridge = new CapturePipeBridge(session, 8, 8, frameRate: 30, preview: preview, layers: layers);
        bridge.BeginAccept();
        using var client = PipeTestIo.Connect(bridge.VideoPipePath);

        var pip = SyntheticFrames.LastPixelInsideLayer(8, 8, camera.X, camera.Y, camera.Width, camera.Height);
        var frame = await ReadUntilAsync(client, f => f[pip] == 50 && f[pip + 1] == 51 && f[pip + 2] == 52);
        Assert.Equal(9, frame[0]);
        Assert.Equal(9, frame[SyntheticFrames.PixelIndex(8, 7, 7)]);
        Assert.True(preview.TryGetLatest(out var slot, out _, out _));
        Assert.Equal(50, slot[pip]);
    }

    [Fact(Timeout = 20000)]
    public async Task CaptureCardFrames_PaintWhenAddedAsSource()
    {
        await using var video = new FakeVideoCaptureSource(8, 8, 3, 4, 5, interval: TimeSpan.FromMilliseconds(10));
        await using var session = new CaptureSession(video, null, null);
        await session.StartAsync();

        var enumerator = new SimulatedCameraDeviceEnumerator();
        enumerator.Add(SmallDevice("sim-card", "Acme HDMI", CameraDeviceKind.CaptureCard));
        using var hub = new CameraDeviceHub(enumerator, new SimulatedCameraHotPlugWatcher());
        var layers = new PreviewLayerGraph();
        var card = layers.AddFromSource(SourceKind.CaptureCard);
        CameraLayerBinder.TryBindFromHub(card, hub, CameraDeviceKind.CaptureCard);
        card.X = 0f;
        card.Y = 0f;
        card.Width = 0.5f;
        card.Height = 0.5f;

        var factory = new FakeCameraCaptureSourceFactory(21, 22, 23);
        await using var pump = new CameraLayerCapturePump(layers, hub, factory);
        await pump.StartAsync(session.Privacy, session.Copies);

        await using var bridge = new CapturePipeBridge(session, 8, 8, frameRate: 30, layers: layers);
        bridge.BeginAccept();
        using var client = PipeTestIo.Connect(bridge.VideoPipePath);

        var frame = await ReadUntilAsync(client, f => f[0] == 21 && f[1] == 22 && f[2] == 23);
        Assert.Equal(3, frame[SyntheticFrames.PixelIndex(8, 7, 7)]);
    }

    [Fact(Timeout = 20000)]
    public async Task Disconnect_FallsBackToStubPixels_OnLaterFrames()
    {
        await using var video = new FakeVideoCaptureSource(8, 8, 6, 7, 8, interval: TimeSpan.FromMilliseconds(10));
        await using var session = new CaptureSession(video, null, null);
        await session.StartAsync();

        var enumerator = new SimulatedCameraDeviceEnumerator();
        var watcher = new SimulatedCameraHotPlugWatcher();
        var device = SmallDevice("sim-cam", "Acme UVC", CameraDeviceKind.Webcam);
        enumerator.Add(device);
        using var hub = new CameraDeviceHub(enumerator, watcher);
        var layers = new PreviewLayerGraph();
        var layouts = new LayoutSession(layers, hub);
        layouts.Apply(NamedLayoutKind.Camera);
        var camera = Assert.Single(layers.Layers, l => l.Kind == PreviewLayerKind.CameraStub);
        camera.StubB = 70;
        camera.StubG = 71;
        camera.StubR = 72;

        var factory = new FakeCameraCaptureSourceFactory(40, 41, 42);
        await using var pump = new CameraLayerCapturePump(layers, hub, factory);
        await pump.StartAsync(session.Privacy, session.Copies);

        await using var bridge = new CapturePipeBridge(session, 8, 8, frameRate: 30, layers: layers);
        bridge.BeginAccept();
        using var client = PipeTestIo.Connect(bridge.VideoPipePath);

        await ReadUntilAsync(client, f => f[0] == 40);

        enumerator.Remove(device.Id);
        watcher.NotifyDevicesChanged();
        var fallback = await ReadUntilAsync(client, f => f[0] == 70 && f[1] == 71 && f[2] == 72);
        Assert.Equal(70, fallback[0]);
    }

    [Fact(Timeout = 20000)]
    public async Task VerticalCanvas_UsesCameraFramesWithPortraitPlacement()
    {
        await using var video = new FakeVideoCaptureSource(16, 8, 6, 7, 8, interval: TimeSpan.FromMilliseconds(10));
        await using var session = new CaptureSession(video, null, null);
        await session.StartAsync();

        var enumerator = new SimulatedCameraDeviceEnumerator();
        enumerator.Add(SmallDevice("sim-cam", "Acme UVC", CameraDeviceKind.Webcam));
        using var hub = new CameraDeviceHub(enumerator, new SimulatedCameraHotPlugWatcher());
        var layers = new PreviewLayerGraph();
        var layouts = new LayoutSession(layers, hub);
        layouts.Apply(NamedLayoutKind.Camera);
        var camera = Assert.Single(layers.Layers, l => l.Kind == PreviewLayerKind.CameraStub);

        var vertical = new VerticalCanvas(8, 16);
        vertical.Enabled = true;
        var placement = vertical.EnsurePlacement(camera);
        placement.X = 0f;
        placement.Y = 0f;
        placement.Width = 1f;
        placement.Height = 0.5f;
        vertical.NotifyMutated();

        var factory = new FakeCameraCaptureSourceFactory(90, 91, 92);
        await using var pump = new CameraLayerCapturePump(layers, hub, factory);
        await pump.StartAsync(session.Privacy, session.Copies);

        var verticalPreview = new PreviewFrameSlot();
        await using var bridge = new CapturePipeBridge(
            session,
            16,
            8,
            frameRate: 30,
            preview: new PreviewFrameSlot(),
            layers: layers,
            verticalCanvas: vertical,
            verticalPreview: verticalPreview);
        bridge.BeginAccept();
        using var client = PipeTestIo.Connect(bridge.VideoPipePath);
        using var audio = PipeTestIo.Connect(bridge.AudioPipePath);

        var deadline = DateTime.UtcNow.AddSeconds(4);
        byte[]? portrait = null;
        while (DateTime.UtcNow < deadline)
        {
            var landscape = new byte[16 * 8 * 4];
            var remaining = deadline - DateTime.UtcNow;
            if (remaining <= TimeSpan.Zero)
            {
                break;
            }

            Assert.Equal(landscape.Length, await PipeTestIo.ReadExactAsync(client, landscape, remaining));
            if (verticalPreview.TryGetLatest(out var slot, out var w, out var h) && w == 8 && h == 16 && slot[0] == 90)
            {
                portrait = slot;
                break;
            }
        }

        Assert.NotNull(portrait);
        Assert.Equal(90, portrait![0]);
        Assert.Equal(91, portrait[1]);
        Assert.Equal(92, portrait[2]);
    }

    [Fact(Timeout = 20000)]
    public async Task PrivacyOff_ClearsPreview_WhileCameraLayoutIsActive()
    {
        await using var video = new FakeVideoCaptureSource(8, 8, 6, 7, 8, interval: TimeSpan.FromMilliseconds(10));
        await using var session = new CaptureSession(video, null, null);
        await session.StartAsync();

        var enumerator = new SimulatedCameraDeviceEnumerator();
        enumerator.Add(SmallDevice("sim-cam", "Acme UVC", CameraDeviceKind.Webcam));
        using var hub = new CameraDeviceHub(enumerator, new SimulatedCameraHotPlugWatcher());
        var preview = new PreviewFrameSlot();
        var layers = new PreviewLayerGraph();
        new LayoutSession(layers, hub).Apply(NamedLayoutKind.Camera);

        var factory = new FakeCameraCaptureSourceFactory(15, 16, 17);
        await using var pump = new CameraLayerCapturePump(layers, hub, factory);
        await pump.StartAsync(session.Privacy, session.Copies);

        await using var bridge = new CapturePipeBridge(session, 8, 8, frameRate: 30, preview: preview, layers: layers);
        bridge.BeginAccept();
        using var client = PipeTestIo.Connect(bridge.VideoPipePath);
        await ReadUntilAsync(client, f => f[0] == 15);

        preview.ShowPrivacyCover();
        session.PrivacyOff();
        Assert.True(preview.IsPrivacyCoverVisible);
        Assert.False(preview.TryGetLatest(out _, out _, out _));
    }

    private static CameraDeviceInfo SmallDevice(string id, string name, CameraDeviceKind kind) => new(
        id,
        name,
        kind,
        IsUvcClassCompliant: true,
        Modes: new[] { new CameraCaptureMode(8, 8, 30, "YUY2") },
        VendorHonestyNote: string.Empty);

    private static async Task<byte[]> ReadUntilAsync(Stream client, Func<byte[], bool> predicate)
    {
        var deadline = DateTime.UtcNow.AddSeconds(4);
        byte[]? last = null;
        while (DateTime.UtcNow < deadline)
        {
            var frame = new byte[8 * 8 * 4];
            var remaining = deadline - DateTime.UtcNow;
            if (remaining <= TimeSpan.Zero)
            {
                break;
            }

            var read = await PipeTestIo.ReadExactAsync(client, frame, remaining);
            Assert.Equal(frame.Length, read);
            last = frame;
            if (predicate(frame))
            {
                return frame;
            }
        }

        throw new TimeoutException(
            "Pipe frames never matched the expected camera pixels. Last B="
            + (last is null ? "none" : last[0].ToString()));
    }
}
