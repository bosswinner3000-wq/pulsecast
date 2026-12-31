using PulseCast.App.Capture;
using PulseCast.App.Capture.Camera;
using PulseCast.App.Tests.Fakes;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Milestone 3.2: simulated camera frames, fallback, disconnect, recovery.</summary>
public class CameraLayerCapturePumpTests
{
    [Fact(Timeout = 15000)]
    public async Task Pump_CopiesSimulatedFramesOntoBoundCameraLayer()
    {
        var enumerator = new SimulatedCameraDeviceEnumerator();
        enumerator.Add(SmallWebcam());
        using var hub = new CameraDeviceHub(enumerator, new SimulatedCameraHotPlugWatcher());
        var graph = new PreviewLayerGraph();
        var layouts = new LayoutSession(graph, hub);
        layouts.Apply(NamedLayoutKind.Camera);
        var camera = Assert.Single(graph.Layers, l => l.Kind == PreviewLayerKind.CameraStub);
        Assert.True(camera.IsBoundToDevice);

        var factory = new FakeCameraCaptureSourceFactory(11, 22, 33);
        await using var pump = new CameraLayerCapturePump(graph, hub, factory);
        var privacy = new PrivacyGate();
        var copies = new CopyAccounting();
        await pump.StartAsync(privacy, copies);

        Assert.True(await WaitUntilAsync(() => camera.TryCopySource(out var bgra, out _, out _) && bgra[0] == 11));
        Assert.True(camera.TryCopySource(out var frame, out var w, out var h));
        Assert.Equal(8, w);
        Assert.Equal(8, h);
        Assert.Equal(11, frame[0]);
        Assert.Equal(22, frame[1]);
        Assert.Equal(33, frame[2]);
        Assert.False(camera.IsDeviceStub);
        Assert.DoesNotContain("placeholder", camera.HonestyNote, StringComparison.OrdinalIgnoreCase);
    }

    [Fact(Timeout = 15000)]
    public async Task Pump_FallsBackToStub_WhenFactoryReturnsNull()
    {
        var enumerator = new SimulatedCameraDeviceEnumerator();
        enumerator.Add(SmallWebcam());
        using var hub = new CameraDeviceHub(enumerator, new SimulatedCameraHotPlugWatcher());
        var graph = new PreviewLayerGraph();
        var layouts = new LayoutSession(graph, hub);
        layouts.Apply(NamedLayoutKind.Camera);
        var camera = Assert.Single(graph.Layers, l => l.Kind == PreviewLayerKind.CameraStub);
        camera.SetSolidSource(8, 8, 1, 2, 3);

        var factory = new FakeCameraCaptureSourceFactory { FailOpen = true };
        await using var pump = new CameraLayerCapturePump(graph, hub, factory);
        await pump.StartAsync(new PrivacyGate(), new CopyAccounting());

        Assert.True(await WaitUntilAsync(() => !camera.TryCopySource(out _, out _, out _)));
        Assert.False(camera.TryCopySource(out _, out _, out _));
        Assert.True(camera.IsDeviceStub);
        Assert.Contains(PreviewLayer.PreviewCaptureInactiveHonesty, camera.HonestyNote, StringComparison.OrdinalIgnoreCase);
    }

    [Fact(Timeout = 15000)]
    public async Task Pump_ClearsFramesOnDisconnect_AndRecoversOnReconnect()
    {
        var enumerator = new SimulatedCameraDeviceEnumerator();
        var watcher = new SimulatedCameraHotPlugWatcher();
        var device = SmallWebcam();
        enumerator.Add(device);
        using var hub = new CameraDeviceHub(enumerator, watcher);
        var graph = new PreviewLayerGraph();
        var layouts = new LayoutSession(graph, hub);
        layouts.Apply(NamedLayoutKind.ScreenAndCamera);
        var camera = Assert.Single(graph.Layers, l => l.Kind == PreviewLayerKind.CameraStub);

        var factory = new FakeCameraCaptureSourceFactory(40, 41, 42);
        await using var pump = new CameraLayerCapturePump(graph, hub, factory);
        await pump.StartAsync(new PrivacyGate(), new CopyAccounting());
        Assert.True(await WaitUntilAsync(() => camera.TryCopySource(out var bgra, out _, out _) && bgra[0] == 40));

        enumerator.Remove(device.Id);
        watcher.NotifyDevicesChanged();
        Assert.True(await WaitUntilAsync(() => !camera.IsBoundToDevice && !camera.TryCopySource(out _, out _, out _)));
        Assert.Contains("plug in", layouts.HonestyNote, StringComparison.OrdinalIgnoreCase);

        enumerator.Add(device);
        watcher.NotifyDevicesChanged();
        Assert.True(await WaitUntilAsync(() => camera.IsBoundToDevice));
        Assert.True(await WaitUntilAsync(() => camera.TryCopySource(out var recovered, out _, out _) && recovered[0] == 40));
        Assert.Contains("Acme UVC", layouts.HonestyNote, StringComparison.Ordinal);
    }

    [Fact(Timeout = 15000)]
    public async Task Pump_PrivacyOff_StopsUpdatingLayerFrames()
    {
        var enumerator = new SimulatedCameraDeviceEnumerator();
        enumerator.Add(SmallWebcam());
        using var hub = new CameraDeviceHub(enumerator, new SimulatedCameraHotPlugWatcher());
        var graph = new PreviewLayerGraph();
        new LayoutSession(graph, hub).Apply(NamedLayoutKind.Camera);
        var camera = Assert.Single(graph.Layers, l => l.Kind == PreviewLayerKind.CameraStub);

        var factory = new FakeCameraCaptureSourceFactory(9, 8, 7);
        await using var pump = new CameraLayerCapturePump(graph, hub, factory);
        var privacy = new PrivacyGate();
        await pump.StartAsync(privacy, new CopyAccounting());
        Assert.True(await WaitUntilAsync(() => camera.TryCopySource(out _, out _, out _)));

        privacy.PrivacyOff();
        camera.ClearSource();
        var deadline = DateTime.UtcNow.AddMilliseconds(250);
        while (DateTime.UtcNow < deadline)
        {
            Assert.False(camera.TryCopySource(out _, out _, out _));
            await Task.Delay(20);
        }
    }

    [Fact(Timeout = 15000)]
    public async Task Pump_PermissionDenied_ShowsPlainWindowsPrivacyInstructions()
    {
        var enumerator = new SimulatedCameraDeviceEnumerator();
        enumerator.Add(SmallWebcam());
        using var hub = new CameraDeviceHub(enumerator, new SimulatedCameraHotPlugWatcher());
        var graph = new PreviewLayerGraph();
        new LayoutSession(graph, hub).Apply(NamedLayoutKind.Camera);
        var camera = Assert.Single(graph.Layers, l => l.Kind == PreviewLayerKind.CameraStub);
        var factory = new FakeCameraCaptureSourceFactory
        {
            OpenException = new InvalidOperationException(
                "Camera access is blocked. Allow camera access in Windows privacy settings, then retry.")
        };
        await using var pump = new CameraLayerCapturePump(graph, hub, factory);

        await pump.StartAsync(new PrivacyGate(), new CopyAccounting());

        Assert.Contains("Windows privacy settings", camera.HonestyNote, StringComparison.OrdinalIgnoreCase);
        Assert.True(camera.IsDeviceStub);
    }

    [Fact(Timeout = 15000)]
    public async Task Pump_StartFailure_KeepsPlainCameraIssueVisible()
    {
        var enumerator = new SimulatedCameraDeviceEnumerator();
        enumerator.Add(SmallWebcam());
        using var hub = new CameraDeviceHub(enumerator, new SimulatedCameraHotPlugWatcher());
        var graph = new PreviewLayerGraph();
        new LayoutSession(graph, hub).Apply(NamedLayoutKind.Camera);
        var camera = Assert.Single(graph.Layers, l => l.Kind == PreviewLayerKind.CameraStub);
        var factory = new FakeCameraCaptureSourceFactory
        {
            CreateSource = (_, _) => new StartFailingSource(
                new InvalidOperationException("The camera is in use by another app. Close that app's camera, then retry."))
        };
        await using var pump = new CameraLayerCapturePump(graph, hub, factory);

        await pump.StartAsync(new PrivacyGate(), new CopyAccounting());

        Assert.Contains("in use by another app", camera.HonestyNote, StringComparison.OrdinalIgnoreCase);
        Assert.True(camera.IsDeviceStub);
    }

    [Fact(Timeout = 15000)]
    public async Task Pump_UnexpectedClose_ExplainsCameraDisconnected()
    {
        var enumerator = new SimulatedCameraDeviceEnumerator();
        enumerator.Add(SmallWebcam());
        using var hub = new CameraDeviceHub(enumerator, new SimulatedCameraHotPlugWatcher());
        var graph = new PreviewLayerGraph();
        new LayoutSession(graph, hub).Apply(NamedLayoutKind.Camera);
        var camera = Assert.Single(graph.Layers, l => l.Kind == PreviewLayerKind.CameraStub);
        var factory = new FakeCameraCaptureSourceFactory();
        await using var pump = new CameraLayerCapturePump(graph, hub, factory);
        await pump.StartAsync(new PrivacyGate(), new CopyAccounting());
        Assert.True(await WaitUntilAsync(() => camera.HasLiveCapture));

        factory.Opened.Single().CloseSource();

        Assert.True(await WaitUntilAsync(() =>
            camera.HonestyNote.Contains("disconnected", StringComparison.OrdinalIgnoreCase)));
        Assert.True(camera.IsDeviceStub);
    }

    [Fact]
    public void Compositor_BlitsLiveCameraFrame_ThenStubAfterClear()
    {
        var canvas = SyntheticFrames.Solid(8, 8, 1, 1, 1);
        var graph = new PreviewLayerGraph();
        var camera = graph.AddFromCatalog(PreviewLayerKind.CameraStub);
        camera.X = 0f;
        camera.Y = 0f;
        camera.Width = 1f;
        camera.Height = 1f;
        camera.StubB = 70;
        camera.StubG = 71;
        camera.StubR = 72;
        camera.SetSolidSource(8, 8, 11, 22, 33);

        LayerOverlayCompositor.Apply(canvas, 8, 8, graph);
        Assert.Equal(11, canvas[0]);
        Assert.Equal(22, canvas[1]);
        Assert.Equal(33, canvas[2]);

        camera.ClearSource();
        canvas = SyntheticFrames.Solid(8, 8, 1, 1, 1);
        LayerOverlayCompositor.Apply(canvas, 8, 8, graph);
        Assert.Equal(70, canvas[0]);
        Assert.Equal(71, canvas[1]);
        Assert.Equal(72, canvas[2]);
    }

    private sealed class StartFailingSource : IVideoCaptureSource
    {
        private readonly Exception _exception;

        public StartFailingSource(Exception exception) => _exception = exception;

        public string DisplayName => "Failing camera";
        public int Width => 8;
        public int Height => 8;
        public int Generation => 1;
        public bool IsClosed => true;

        public event Action? SourceClosed { add { } remove { } }
        public event Action<int, int>? SizeChanged { add { } remove { } }

        public Task StartAsync(
            BoundedSampleQueue<VideoFrameSample> sink,
            PrivacyGate privacy,
            CopyAccounting copies,
            CancellationToken cancellationToken) => Task.FromException(_exception);

        public Task StopAsync() => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private static CameraDeviceInfo SmallWebcam() => new(
        "sim-small-cam",
        "Acme UVC",
        CameraDeviceKind.Webcam,
        IsUvcClassCompliant: true,
        Modes: new[] { new CameraCaptureMode(8, 8, 30, "YUY2") },
        VendorHonestyNote: string.Empty);

    private static async Task<bool> WaitUntilAsync(Func<bool> predicate, int timeoutMs = 3000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < deadline)
        {
            if (predicate())
            {
                return true;
            }

            await Task.Delay(15);
        }

        return predicate();
    }
}
