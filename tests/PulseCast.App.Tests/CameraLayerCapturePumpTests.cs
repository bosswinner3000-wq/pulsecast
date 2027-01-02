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
        var source = factory.Opened.Single();
        Assert.True(await WaitUntilAsync(() => !camera.HasLiveCapture && source.IsClosed));
        Assert.DoesNotContain("disconnected", camera.HonestyNote, StringComparison.OrdinalIgnoreCase);
        hub.Refresh();
        graph.NotifyMutated();
        await Task.Delay(150);
        Assert.False(camera.HasLiveCapture);
        Assert.Single(factory.Opened);

        privacy.EnableCapture();
        Assert.True(await WaitUntilAsync(() => camera.HasLiveCapture));
        Assert.Equal(2, factory.Opened.Count);
    }

    [Fact(Timeout = 15000)]
    public async Task Pump_PrivacyOff_ReleasesLiveCameraWhileAnotherOpenIsPending()
    {
        var first = SmallWebcam();
        var second = SmallWebcam() with { Id = "sim-second-cam", PlainName = "Second UVC" };
        var enumerator = new SimulatedCameraDeviceEnumerator();
        enumerator.Add(first);
        enumerator.Add(second);
        using var hub = new CameraDeviceHub(enumerator, new SimulatedCameraHotPlugWatcher());
        var graph = new PreviewLayerGraph();
        var live = graph.AddFromCatalog(PreviewLayerKind.CameraStub);
        CameraLayerBinder.Bind(live, first, first.Modes[0]);
        var liveSource = new SimulatedCameraCaptureSource(first, first.Modes[0]);
        var lateSource = new ControllableCameraSource();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var factory = new FakeCameraCaptureSourceFactory
        {
            CreateSource = (device, _) =>
            {
                if (device.Id == first.Id)
                {
                    return liveSource;
                }

                entered.TrySetResult();
                release.Task.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
                return lateSource;
            }
        };
        await using var pump = new CameraLayerCapturePump(graph, hub, factory);
        var privacy = new PrivacyGate();
        await pump.StartAsync(privacy, new CopyAccounting());
        Assert.True(await WaitUntilAsync(() => live.HasLiveCapture));

        var pending = graph.AddFromCatalog(PreviewLayerKind.CameraStub);
        CameraLayerBinder.Bind(pending, second, second.Modes[0]);
        graph.NotifyMutated();
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
            privacy.PrivacyOff();
            Assert.False(live.HasLiveCapture);
            Assert.True(await WaitUntilAsync(() => liveSource.IsClosed));
        }
        finally
        {
            release.TrySetResult();
        }

        Assert.True(await WaitUntilAsync(() => lateSource.StopCompleted));
        Assert.False(pending.HasLiveCapture);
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

    [Fact(Timeout = 15000)]
    public async Task Pump_StartComFailure_MapsWindowsPrivacyInstructions()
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
                new System.Runtime.InteropServices.COMException(
                    "Access denied.",
                    unchecked((int)0x80070005)))
        };
        await using var pump = new CameraLayerCapturePump(graph, hub, factory);

        await pump.StartAsync(new PrivacyGate(), new CopyAccounting());

        Assert.Contains("Windows privacy settings", camera.HonestyNote, StringComparison.OrdinalIgnoreCase);
    }

    [Fact(Timeout = 15000)]
    public async Task Pump_UnexpectedClose_WaitsForExplicitRetry_ThenOpensFreshSource()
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
        Assert.True(await WaitUntilAsync(() => camera.HonestyNote.Contains(
            "disconnected",
            StringComparison.OrdinalIgnoreCase)));
        await Task.Delay(150);
        Assert.Single(factory.Opened);

        graph.NotifyMutated();
        await Task.Delay(150);
        Assert.Single(factory.Opened);

        hub.Refresh();

        Assert.True(await WaitUntilAsync(() => factory.Opened.Count == 2 && camera.HasLiveCapture));
        Assert.Equal(2, factory.Opened.Count);
    }

    [Fact(Timeout = 15000)]
    public async Task Pump_IntentionalStop_DoesNotShowDisconnectOrReopen()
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

        await pump.StopAsync();
        await Task.Delay(150);

        Assert.DoesNotContain("disconnected", camera.HonestyNote, StringComparison.OrdinalIgnoreCase);
        Assert.Single(factory.Opened);
        Assert.True(factory.Opened[0].IsClosed);
    }

    [Fact(Timeout = 15000)]
    public async Task Pump_EmptyModeRefresh_KeepsTheLiveSourceOpen()
    {
        var enumerator = new SimulatedCameraDeviceEnumerator();
        var device = SmallWebcam();
        enumerator.Add(device);
        using var hub = new CameraDeviceHub(enumerator, new SimulatedCameraHotPlugWatcher());
        var graph = new PreviewLayerGraph();
        var camera = graph.AddFromCatalog(PreviewLayerKind.CameraStub);
        CameraLayerBinder.Bind(camera, device, device.Modes[0]);
        var factory = new FakeCameraCaptureSourceFactory(40, 41, 42);
        await using var pump = new CameraLayerCapturePump(graph, hub, factory);
        await pump.StartAsync(new PrivacyGate(), new CopyAccounting());
        Assert.True(await WaitUntilAsync(() => camera.TryCopySource(out var bgra, out _, out _) && bgra[0] == 40));

        enumerator.Add(device with { Modes = Array.Empty<CameraCaptureMode>() });
        hub.Refresh();
        await Task.Delay(150);

        Assert.True(camera.HasLiveCapture);
        Assert.Single(factory.Opened);
        Assert.False(factory.Opened[0].IsClosed);
        Assert.True(camera.TryCopySource(out var stillLive, out _, out _) && stillLive[0] == 40);
    }

    [Fact(Timeout = 15000)]
    public async Task Pump_ProbeFailure_ShowsMappedWindowsPrivacyInstructions()
    {
        var enumerator = new SimulatedCameraDeviceEnumerator();
        enumerator.Add(SmallWebcam() with
        {
            Modes = Array.Empty<CameraCaptureMode>(),
            ModeProbeHResult = unchecked((int)0x80070005)
        });
        using var hub = new CameraDeviceHub(enumerator, new SimulatedCameraHotPlugWatcher());
        var graph = new PreviewLayerGraph();
        var camera = graph.AddFromCatalog(PreviewLayerKind.CameraStub);
        var device = enumerator.Enumerate().Single();
        CameraLayerBinder.BindListedDevice(camera, device);
        var factory = new FakeCameraCaptureSourceFactory();
        await using var pump = new CameraLayerCapturePump(graph, hub, factory);

        await pump.StartAsync(new PrivacyGate(), new CopyAccounting());

        Assert.Contains("Windows privacy settings", camera.HonestyNote, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(factory.Opened);
    }

    [Fact(Timeout = 15000)]
    public async Task Pump_ExactModeIdentity_ReopensWhenNativeRateChanges()
    {
        var ntsc = new CameraCaptureMode(8, 8, 30, "YUY2", 30000, 1001);
        var integer = new CameraCaptureMode(8, 8, 30, "YUY2", 30, 1);
        var device = SmallWebcam() with { Modes = new[] { ntsc, integer } };
        var enumerator = new SimulatedCameraDeviceEnumerator();
        enumerator.Add(device);
        using var hub = new CameraDeviceHub(enumerator, new SimulatedCameraHotPlugWatcher());
        var graph = new PreviewLayerGraph();
        var camera = graph.AddFromCatalog(PreviewLayerKind.CameraStub);
        CameraLayerBinder.Bind(camera, device, ntsc);
        var openedKeys = new List<string>();
        var factory = new FakeCameraCaptureSourceFactory
        {
            CreateSource = (_, mode) =>
            {
                openedKeys.Add(mode.IdentityKey);
                return new SimulatedCameraCaptureSource(device, mode);
            }
        };
        await using var pump = new CameraLayerCapturePump(graph, hub, factory);
        await pump.StartAsync(new PrivacyGate(), new CopyAccounting());
        Assert.True(await WaitUntilAsync(() => camera.HasLiveCapture));
        Assert.Equal(ntsc.IdentityKey, openedKeys.Single());

        CameraLayerBinder.Bind(camera, device, integer);
        graph.NotifyMutated();

        Assert.True(await WaitUntilAsync(() => openedKeys.Count == 2 && camera.HasLiveCapture));
        Assert.Equal(integer.IdentityKey, openedKeys[1]);
    }

    [Fact(Timeout = 15000)]
    public async Task Pump_CloseDuringStart_KeepsTheCaptureIssue()
    {
        var enumerator = new SimulatedCameraDeviceEnumerator();
        enumerator.Add(SmallWebcam());
        using var hub = new CameraDeviceHub(enumerator, new SimulatedCameraHotPlugWatcher());
        var graph = new PreviewLayerGraph();
        new LayoutSession(graph, hub).Apply(NamedLayoutKind.Camera);
        var camera = Assert.Single(graph.Layers, l => l.Kind == PreviewLayerKind.CameraStub);
        var source = new ControllableCameraSource { CloseDuringStart = true };
        var factory = new FakeCameraCaptureSourceFactory { CreateSource = (_, _) => source };
        await using var pump = new CameraLayerCapturePump(graph, hub, factory);

        await pump.StartAsync(new PrivacyGate(), new CopyAccounting());

        Assert.True(await WaitUntilAsync(() => camera.HonestyNote.Contains(
            "disconnected",
            StringComparison.OrdinalIgnoreCase)));
        Assert.True(camera.IsDeviceStub);
    }

    [Fact(Timeout = 15000)]
    public async Task Pump_LateClose_DoesNotClobberAReplacementFrame()
    {
        var first = SmallWebcam();
        var second = SmallWebcam() with { Id = "sim-second-cam", PlainName = "Second UVC" };
        var enumerator = new SimulatedCameraDeviceEnumerator();
        enumerator.Add(first);
        enumerator.Add(second);
        using var hub = new CameraDeviceHub(enumerator, new SimulatedCameraHotPlugWatcher());
        var graph = new PreviewLayerGraph();
        var camera = graph.AddFromCatalog(PreviewLayerKind.CameraStub);
        CameraLayerBinder.Bind(camera, first, first.Modes[0]);
        var closing = new ControllableCameraSource();
        var replacement = new ControllableCameraSource();
        var opened = 0;
        var factory = new FakeCameraCaptureSourceFactory
        {
            CreateSource = (device, _) =>
            {
                opened++;
                return device.Id == first.Id ? closing : replacement;
            }
        };
        await using var pump = new CameraLayerCapturePump(graph, hub, factory);
        await pump.StartAsync(new PrivacyGate(), new CopyAccounting());
        Assert.True(await WaitUntilAsync(() => opened == 1));

        closing.HoldFailureHResult();
        var closeTask = Task.Run(() => closing.CloseSource());
        try
        {
            Assert.True(closing.WaitForFailureHResultRead(TimeSpan.FromSeconds(3)));
            CameraLayerBinder.Bind(camera, second, second.Modes[0]);
            graph.NotifyMutated();
            Assert.True(await WaitUntilAsync(() => opened == 2 && replacement.TryEnqueue(70, 71, 72)));
            Assert.True(await WaitUntilAsync(() => camera.TryCopySource(out var bgra, out _, out _) && bgra[0] == 70));
        }
        finally
        {
            closing.ReleaseFailureHResult();
        }

        await closeTask.WaitAsync(TimeSpan.FromSeconds(3));
        await Task.Delay(150);

        Assert.True(camera.HasLiveCapture);
        Assert.True(camera.TryCopySource(out var kept, out _, out _) && kept[0] == 70);
        Assert.DoesNotContain("disconnected", camera.HonestyNote, StringComparison.OrdinalIgnoreCase);
    }

    [Fact(Timeout = 15000)]
    public async Task Pump_StopAsync_WaitsForFailedSourceTeardown()
    {
        var enumerator = new SimulatedCameraDeviceEnumerator();
        enumerator.Add(SmallWebcam());
        using var hub = new CameraDeviceHub(enumerator, new SimulatedCameraHotPlugWatcher());
        var graph = new PreviewLayerGraph();
        new LayoutSession(graph, hub).Apply(NamedLayoutKind.Camera);
        var camera = Assert.Single(graph.Layers, l => l.Kind == PreviewLayerKind.CameraStub);
        var source = new ControllableCameraSource { StopDelayMs = 200 };
        var factory = new FakeCameraCaptureSourceFactory { CreateSource = (_, _) => source };
        await using var pump = new CameraLayerCapturePump(graph, hub, factory);
        await pump.StartAsync(new PrivacyGate(), new CopyAccounting());
        source.TryEnqueue(11, 22, 33);
        Assert.True(await WaitUntilAsync(() => camera.HasLiveCapture));

        source.CloseSource();
        Assert.True(await WaitUntilAsync(() => camera.HonestyNote.Contains(
            "disconnected",
            StringComparison.OrdinalIgnoreCase)));

        await pump.StopAsync();
        Assert.True(source.StopCompleted);
    }

    [Fact(Timeout = 15000)]
    public async Task Pump_UnexpectedCloseThenDeviceRemoval_KeepsDisconnectIssue()
    {
        var enumerator = new SimulatedCameraDeviceEnumerator();
        var watcher = new SimulatedCameraHotPlugWatcher();
        var device = SmallWebcam();
        enumerator.Add(device);
        using var hub = new CameraDeviceHub(enumerator, watcher);
        var graph = new PreviewLayerGraph();
        var camera = graph.AddFromCatalog(PreviewLayerKind.CameraStub);
        CameraLayerBinder.Bind(camera, device, device.Modes[0]);
        var factory = new FakeCameraCaptureSourceFactory();
        await using var pump = new CameraLayerCapturePump(graph, hub, factory);
        await pump.StartAsync(new PrivacyGate(), new CopyAccounting());
        Assert.True(await WaitUntilAsync(() => camera.HasLiveCapture));

        factory.Opened.Single().CloseSource();
        Assert.True(await WaitUntilAsync(() => camera.HonestyNote.Contains(
            "disconnected",
            StringComparison.OrdinalIgnoreCase)));
        enumerator.Remove(device.Id);
        watcher.NotifyDevicesChanged();

        await Task.Delay(150);
        Assert.True(camera.IsBoundToDevice);
        Assert.Contains("disconnected", camera.HonestyNote, StringComparison.OrdinalIgnoreCase);
    }

    [Fact(Timeout = 15000)]
    public async Task Pump_AsyncAccessDenied_MapsWindowsPrivacyInstructions()
    {
        var enumerator = new SimulatedCameraDeviceEnumerator();
        enumerator.Add(SmallWebcam());
        using var hub = new CameraDeviceHub(enumerator, new SimulatedCameraHotPlugWatcher());
        var graph = new PreviewLayerGraph();
        new LayoutSession(graph, hub).Apply(NamedLayoutKind.Camera);
        var camera = Assert.Single(graph.Layers, l => l.Kind == PreviewLayerKind.CameraStub);
        var source = new ControllableCameraSource();
        var factory = new FakeCameraCaptureSourceFactory { CreateSource = (_, _) => source };
        await using var pump = new CameraLayerCapturePump(graph, hub, factory);
        await pump.StartAsync(new PrivacyGate(), new CopyAccounting());

        source.CloseSource(unchecked((int)0x80070005));

        Assert.True(await WaitUntilAsync(() => camera.HonestyNote.Contains(
            "Windows privacy settings",
            StringComparison.OrdinalIgnoreCase)));
        Assert.DoesNotContain("disconnected", camera.HonestyNote, StringComparison.OrdinalIgnoreCase);
    }

    [Fact(Timeout = 15000)]
    public async Task Pump_ClosedSource_CannotPublishAQueuedFrame()
    {
        var enumerator = new SimulatedCameraDeviceEnumerator();
        enumerator.Add(SmallWebcam());
        using var hub = new CameraDeviceHub(enumerator, new SimulatedCameraHotPlugWatcher());
        var graph = new PreviewLayerGraph();
        new LayoutSession(graph, hub).Apply(NamedLayoutKind.Camera);
        var camera = Assert.Single(graph.Layers, l => l.Kind == PreviewLayerKind.CameraStub);
        var source = new ControllableCameraSource();
        var factory = new FakeCameraCaptureSourceFactory { CreateSource = (_, _) => source };
        await using var pump = new CameraLayerCapturePump(graph, hub, factory);
        await pump.StartAsync(new PrivacyGate(), new CopyAccounting());

        source.CloseSource();
        source.TryEnqueue(91, 92, 93);

        Assert.True(await WaitUntilAsync(() => camera.HonestyNote.Contains(
            "disconnected",
            StringComparison.OrdinalIgnoreCase)));
        await Task.Delay(150);
        Assert.False(camera.HasLiveCapture);
        Assert.True(camera.IsDeviceStub);
    }

    [Fact]
    public void Pump_StartAndStop_OffloadOpenAndTeardownFromSta()
    {
        Exception? threadFault = null;
        using var done = new ManualResetEventSlim(false);
        var thread = new Thread(() =>
        {
            try
            {
                var enumerator = new SimulatedCameraDeviceEnumerator();
                enumerator.Add(SmallWebcam());
                using var hub = new CameraDeviceHub(enumerator, new SimulatedCameraHotPlugWatcher());
                var graph = new PreviewLayerGraph();
                new LayoutSession(graph, hub).Apply(NamedLayoutKind.Camera);
                var factory = new ApartmentRecordingFactory();
                var pump = new CameraLayerCapturePump(graph, hub, factory);

                pump.StartAsync(new PrivacyGate(), new CopyAccounting()).GetAwaiter().GetResult();
                pump.StopAsync().GetAwaiter().GetResult();
                pump.DisposeAsync().AsTask().GetAwaiter().GetResult();

                Assert.NotEqual(ApartmentState.STA, factory.OpenApartment);
                Assert.NotEqual(ApartmentState.STA, factory.Source.StopApartment);
            }
            catch (Exception ex)
            {
                threadFault = ex;
            }
            finally
            {
                done.Set();
            }
        });
        thread.IsBackground = true;
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();

        Assert.True(done.Wait(TimeSpan.FromSeconds(10)), "STA camera pump test timed out.");
        Assert.True(threadFault is null, threadFault?.ToString());
    }

    [Fact(Timeout = 15000)]
    public async Task Pump_HideLayer_ClearsLiveFrameWithoutDisconnect()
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

        graph.SetVisible(camera.Id, false);

        var source = factory.Opened.Single();

        // The pump clears the frame before its background teardown stops the source.
        Assert.True(await WaitUntilAsync(() => !camera.HasLiveCapture && source.IsClosed));
        Assert.DoesNotContain("disconnected", camera.HonestyNote, StringComparison.OrdinalIgnoreCase);
    }

    [Fact(Timeout = 15000)]
    public async Task Pump_RebindDuringPendingOpen_RetriesAfterTheFailedAttempt()
    {
        var enumerator = new SimulatedCameraDeviceEnumerator();
        var device = SmallWebcam();
        enumerator.Add(device);
        using var hub = new CameraDeviceHub(enumerator, new SimulatedCameraHotPlugWatcher());
        var graph = new PreviewLayerGraph();
        var camera = graph.AddFromCatalog(PreviewLayerKind.CameraStub);
        CameraLayerBinder.Bind(camera, device, device.Modes[0]);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var opens = 0;
        var factory = new FakeCameraCaptureSourceFactory
        {
            CreateSource = (_, mode) =>
            {
                var n = Interlocked.Increment(ref opens);
                if (n == 1)
                {
                    entered.TrySetResult();
                    release.Task.GetAwaiter().GetResult();
                    throw new InvalidOperationException("first open failed");
                }

                return new SimulatedCameraCaptureSource(device, mode);
            }
        };
        await using var pump = new CameraLayerCapturePump(graph, hub, factory);
        var start = pump.StartAsync(new PrivacyGate(), new CopyAccounting());
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        CameraLayerBinder.Bind(camera, device, device.Modes[0]);
        release.TrySetResult();
        await start;
        graph.NotifyMutated();

        Assert.True(await WaitUntilAsync(() => opens >= 2 && camera.HasLiveCapture));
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

    [Fact(Timeout = 15000)]
    public async Task Pump_HandsOffPooledFrame_AndPrivacyOffDropsItWithBothScaledCopies()
    {
        var enumerator = new SimulatedCameraDeviceEnumerator();
        enumerator.Add(SmallWebcam());
        using var hub = new CameraDeviceHub(enumerator, new SimulatedCameraHotPlugWatcher());
        var graph = new PreviewLayerGraph();
        new LayoutSession(graph, hub).Apply(NamedLayoutKind.Camera);
        var camera = Assert.Single(graph.Layers, l => l.Kind == PreviewLayerKind.CameraStub);
        camera.StubB = 200;
        var source = new ControllableCameraSource();
        var factory = new FakeCameraCaptureSourceFactory { CreateSource = (_, _) => source };
        await using var pump = new CameraLayerCapturePump(graph, hub, factory);
        var privacy = new PrivacyGate();
        await pump.StartAsync(privacy, new CopyAccounting());

        var released = 0;
        var buffer = SyntheticFrames.Solid(8, 8, 11, 22, 33);
        var sample = new VideoFrameSample(8, 8, 0, 1, buffer);
        sample.ReleaseOnDispose(_ => Interlocked.Increment(ref released));
        Assert.True(source.TryEnqueue(sample));
        Assert.True(await WaitUntilAsync(() => camera.HasLiveCapture));

        var held = camera.AcquireSource();
        Assert.NotNull(held);
        Assert.Same(buffer, held.Bgra);
        held.Release();
        Assert.Equal(0, Volatile.Read(ref released));

        var vertical = new VerticalCanvas(8, 16) { Enabled = true };
        LayerOverlayCompositor.Apply(new byte[16 * 8 * 4], 16, 8, graph);
        LayerOverlayCompositor.ApplyWithPlacements(new byte[8 * 16 * 4], 8, 16, graph, vertical);
        Assert.True(camera.LandscapeScale.HoldsPixels);
        Assert.True(camera.VerticalScale.HoldsPixels);

        privacy.PrivacyOff();

        Assert.False(camera.HasLiveCapture);
        Assert.Equal(1, Volatile.Read(ref released));
        Assert.False(camera.LandscapeScale.HoldsPixels);
        Assert.False(camera.VerticalScale.HoldsPixels);
        var after = new byte[16 * 8 * 4];
        LayerOverlayCompositor.Apply(after, 16, 8, graph);
        Assert.Equal(200, after[0]);
    }

    private sealed class ControllableCameraSource : IVideoCaptureSource
    {
        private readonly ManualResetEventSlim _failureGate = new(true);
        private readonly ManualResetEventSlim _failureRead = new(false);
        private BoundedSampleQueue<VideoFrameSample>? _sink;
        private int _closed = 1;
        private int? _failureHResult;

        public string DisplayName => "Controllable camera";
        public int Width => 8;
        public int Height => 8;
        public int Generation => 1;
        public bool IsClosed => Volatile.Read(ref _closed) != 0;
        public bool CloseDuringStart { get; set; }
        public int StopDelayMs { get; set; }
        public bool StopCompleted { get; private set; }
        public int? FailureHResult
        {
            get
            {
                _failureRead.Set();
                _failureGate.Wait();
                return _failureHResult;
            }
        }

        public event Action? SourceClosed;
        public event Action<int, int>? SizeChanged { add { } remove { } }

        public Task StartAsync(
            BoundedSampleQueue<VideoFrameSample> sink,
            PrivacyGate privacy,
            CopyAccounting copies,
            CancellationToken cancellationToken)
        {
            _sink = sink;
            Interlocked.Exchange(ref _closed, 0);
            if (CloseDuringStart)
            {
                CloseSource();
            }

            return Task.CompletedTask;
        }

        public void HoldFailureHResult()
        {
            _failureRead.Reset();
            _failureGate.Reset();
        }

        public bool WaitForFailureHResultRead(TimeSpan timeout) => _failureRead.Wait(timeout);

        public void ReleaseFailureHResult() => _failureGate.Set();

        public void CloseSource(int? hresult = null)
        {
            _failureHResult = hresult;
            if (Interlocked.Exchange(ref _closed, 1) == 0)
            {
                SourceClosed?.Invoke();
            }
        }

        public bool TryEnqueue(VideoFrameSample sample) => _sink?.TryEnqueue(sample) ?? false;

        public bool TryEnqueue(byte b, byte g, byte r)
        {
            if (_sink is null)
            {
                return false;
            }

            var pixels = new byte[Width * Height * 4];
            for (var i = 0; i < pixels.Length; i += 4)
            {
                pixels[i] = b;
                pixels[i + 1] = g;
                pixels[i + 2] = r;
                pixels[i + 3] = 255;
            }

            try
            {
                return _sink.TryEnqueue(new VideoFrameSample(Width, Height, 0, Generation, pixels));
            }
            catch (ObjectDisposedException)
            {
                return false;
            }
        }

        public async Task StopAsync()
        {
            if (StopDelayMs > 0)
            {
                await Task.Delay(StopDelayMs);
            }

            Interlocked.Exchange(ref _closed, 1);
            StopCompleted = true;
        }

        public ValueTask DisposeAsync()
        {
            Interlocked.Exchange(ref _closed, 1);
            StopCompleted = true;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class ApartmentRecordingFactory : ICameraCaptureSourceFactory
    {
        public string BackendDescription => "Apartment recording fake";
        public ApartmentState OpenApartment { get; private set; }
        public ApartmentRecordingSource Source { get; } = new();

        public IVideoCaptureSource TryOpen(CameraDeviceInfo device, CameraCaptureMode mode)
        {
            OpenApartment = Thread.CurrentThread.GetApartmentState();
            return Source;
        }
    }

    private sealed class ApartmentRecordingSource : IVideoCaptureSource
    {
        private int _closed = 1;

        public string DisplayName => "Apartment recording camera";
        public int Width => 8;
        public int Height => 8;
        public int Generation => 1;
        public bool IsClosed => Volatile.Read(ref _closed) != 0;
        public ApartmentState StopApartment { get; private set; }

        public event Action? SourceClosed { add { } remove { } }
        public event Action<int, int>? SizeChanged { add { } remove { } }

        public Task StartAsync(
            BoundedSampleQueue<VideoFrameSample> sink,
            PrivacyGate privacy,
            CopyAccounting copies,
            CancellationToken cancellationToken)
        {
            Interlocked.Exchange(ref _closed, 0);
            return Task.CompletedTask;
        }

        public Task StopAsync()
        {
            StopApartment = Thread.CurrentThread.GetApartmentState();
            Interlocked.Exchange(ref _closed, 1);
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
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
