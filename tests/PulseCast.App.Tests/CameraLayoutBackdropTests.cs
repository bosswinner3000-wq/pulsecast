using PulseCast.App.Capture;
using PulseCast.App.Capture.Camera;
using PulseCast.App.Services;
using PulseCast.App.Tests.Fakes;
using Xunit;

namespace PulseCast.App.Tests;

[Collection("PulseCastConfigFile")]
public class CameraLayoutBackdropTests : IAsyncLifetime
{
    private readonly StreamService _service = new(_ => throw new InvalidOperationException("No FFmpeg in this test."),
        new CameraDeviceHub(new SimulatedCameraDeviceEnumerator(), new SimulatedCameraHotPlugWatcher()));

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await _service.StopPreviewAsync();
        await _service.DisposeAsync();
    }

    private static CaptureSession Screen() =>
        new(new FakeVideoCaptureSource(16, 8, 60, 70, 80, interval: TimeSpan.FromMilliseconds(10)), null, null);

    private PreviewLayer ShrinkCamera()
    {
        _service.Layouts.Apply(NamedLayoutKind.Camera);
        var camera = _service.Layers.Layers[0];
        (camera.StubB, camera.StubG, camera.StubR) = (10, 20, 30);
        _service.Layers.SetGeometry(camera.Id, 0.5f, 0f, 0.5f, 1f);
        return camera;
    }

    private static bool Shows(PreviewFrameSlot slot, byte left) =>
        slot.TryGetLatest(out var frame, out _, out _) && frame[0] == left && frame[3] == 255;

    [Fact(Timeout = 20000)]
    public async Task CameraLayout_HidesTheScreenOnThePipeAndPreview()
    {
        var camera = ShrinkCamera();
        await using var session = Screen();
        await session.StartAsync();
        var preview = new PreviewFrameSlot();
        await using var bridge = new CapturePipeBridge(session, 16, 8, frameRate: 30, preview: preview,
            layers: _service.Layers, verticalCanvas: _service.Vertical);
        bridge.BeginAccept();
        using var client = PipeTestIo.Connect(bridge.VideoPipePath);
        var frame = new byte[16 * 8 * 4];

        async Task<byte[]> Until(byte left, byte right)
        {
            var budget = new PipeTestIo.ReadBudget(TimeSpan.FromSeconds(5));
            while (true)
            {
                Assert.Equal(frame.Length, await PipeTestIo.ReadExactAsync(client, frame, budget.Next()));
                if (frame[0] == left && frame[60] == right) return frame;
            }
        }

        Assert.Equal(frame.Length, await PipeTestIo.ReadExactAsync(client, frame, PipeTestIo.DefaultReadTimeout));
        Assert.Equal(new byte[] { 0, 0, 0, 255 }, frame[..4]);
        Assert.Equal(10, frame[60]);
        Assert.True(preview.TryGetLatest(out var shown, out _, out _));
        Assert.Equal(frame, shown);

        _service.Layers.SetVisible(camera.Id, false);
        await Until(0, 0);
        Assert.True(SpinWait.SpinUntil(() => preview.TryGetLatest(out var f, out _, out _) && f[60] == 0, 5000));

        _service.Layouts.Apply(NamedLayoutKind.ScreenAndCamera);
        await Until(60, 60);
        _service.Layouts.Apply(NamedLayoutKind.Camera);
        await Until(0, 10);
        _service.Layouts.Apply(NamedLayoutKind.Screen);
        await Until(60, 60);
    }

    [Fact(Timeout = 20000)]
    public async Task CameraLayout_ShowsTheStandInBeneathOverlaysOnTheMainOutput()
    {
        var phone = _service.Layers.AddFromCatalog(PreviewLayerKind.PhoneStub);
        _service.Layers.SetGeometry(phone.Id, 0f, 0f, 1f, 1f);
        phone.BoundDeviceId = "phone";
        (phone.StubB, phone.StubG, phone.StubR) = (100, 110, 120);
        _service.Layouts.Apply(NamedLayoutKind.Camera);
        var image = _service.Layers.AddFromCatalog(PreviewLayerKind.Image);
        _service.Layers.SetGeometry(image.Id, 0.5f, 0f, 0.5f, 1f);
        image.SetSolidSource(8, 8, 200, 0, 0);
        _service.Layers.MoveEarlier(image.Id);
        _service.Layers.MoveEarlier(image.Id);

        Assert.True(await _service.StartPreviewAsync(Screen(), 16, 8));
        Assert.True(SpinWait.SpinUntil(() => _service.Preview.TryGetLatest(out _, out _, out _), 5000));
        Assert.True(_service.Preview.TryGetLatest(out var frame, out _, out _));
        Assert.Equal((100, 200), (frame[0], frame[60]));

        _service.Layouts.Apply(NamedLayoutKind.ScreenAndCamera);
        _service.Layers.SetGeometry(_service.Layers.Layers[2].Id, 0f, 0f, 1f, 1f);
        Assert.True(SpinWait.SpinUntil(() => Shows(_service.Preview, 48), 5000));
    }

    [Fact(Timeout = 20000)]
    public async Task CameraLayout_HidesTheScreenInThePreviewBeforeGoingLive()
    {
        var camera = ShrinkCamera();
        _service.Layers.Remove(camera.Id);
        Assert.True(await _service.StartPreviewAsync(Screen(), 16, 8));
        Assert.True(SpinWait.SpinUntil(() => _service.Preview.TryGetLatest(out _, out _, out _), 5000));
        Assert.True(Shows(_service.Preview, 0));

        _service.Layouts.Apply(NamedLayoutKind.Screen);
        Assert.True(SpinWait.SpinUntil(() => Shows(_service.Preview, 60), 5000));
    }
}
