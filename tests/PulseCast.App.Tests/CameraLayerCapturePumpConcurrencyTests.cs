using PulseCast.App.Capture;
using PulseCast.App.Capture.Camera;
using PulseCast.App.Tests.Fakes;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Milestone 3.2 review: concurrent pump syncs must not leak an open camera source.</summary>
public class CameraLayerCapturePumpConcurrencyTests
{
    [Fact(Timeout = 15000)]
    public async Task ConcurrentSync_DoesNotLeakReplacedCameraSource()
    {
        var enumerator = new SimulatedCameraDeviceEnumerator();
        enumerator.Add(SmallWebcam());
        using var hub = new CameraDeviceHub(enumerator, new SimulatedCameraHotPlugWatcher());
        var graph = new PreviewLayerGraph();
        new LayoutSession(graph, hub).Apply(NamedLayoutKind.Camera);
        var camera = Assert.Single(graph.Layers, l => l.Kind == PreviewLayerKind.CameraStub);

        var factory = new FakeCameraCaptureSourceFactory(11, 22, 33) { OpenDelayMs = 40 };
        await using var pump = new CameraLayerCapturePump(graph, hub, factory);
        await pump.StartAsync(new PrivacyGate(), new CopyAccounting());
        Assert.True(await WaitUntilAsync(() => camera.TryCopySource(out var bgra, out _, out _) && bgra[0] == 11));

        var bursts = Enumerable.Range(0, 8).Select(_ => Task.Run(() =>
        {
            graph.NotifyMutated();
            hub.Refresh();
        }));
        await Task.WhenAll(bursts);
        await Task.Delay(250);

        Assert.True(await WaitUntilAsync(() => factory.Opened.Count(s => !s.IsClosed) == 1));
        Assert.Equal(1, factory.Opened.Count(s => !s.IsClosed));
        Assert.All(factory.Opened.Where(s => s.IsClosed), s => Assert.True(s.IsClosed));

        await pump.StopAsync();
        Assert.True(await WaitUntilAsync(() => factory.Opened.All(s => s.IsClosed)));
        Assert.All(factory.Opened, source => Assert.True(source.IsClosed));
    }

    private static CameraDeviceInfo SmallWebcam() => new(
        "sim-small-cam",
        "Acme UVC",
        CameraDeviceKind.Webcam,
        IsUvcClassCompliant: true,
        Modes: new[] { new CameraCaptureMode(8, 8, 30, "YUY2") },
        VendorHonestyNote: string.Empty);

    private static async Task<bool> WaitUntilAsync(Func<bool> predicate, int timeoutMs = 4000)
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
