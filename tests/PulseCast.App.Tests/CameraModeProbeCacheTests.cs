using PulseCast.App.Capture;
using PulseCast.App.Capture.Camera;
using PulseCast.App.Tests.Fakes;
using Xunit;

namespace PulseCast.App.Tests;

public class CameraModeProbeCacheTests
{
    private static readonly CameraCaptureMode Mode = new(8, 8, 30, "YUY2");
    private static readonly CameraModeProbeResult Found = new(new[] { Mode }, null);

    [Fact]
    public void TryGetOrProbe_CachesTheResultAndSkipsASecondProbe()
    {
        var probes = 0;
        var cache = new CameraModeProbeCache(_ =>
        {
            probes++;
            return Found;
        });

        Assert.True(cache.TryGetOrProbe("mf-cam-1", out _));
        Assert.True(cache.TryGetOrProbe("mf-cam-1", out var second));

        Assert.Equal(1, probes);
        Assert.Equal(Mode, Assert.Single(second.Modes));
    }

    [Fact]
    public void TryGetOrProbe_NeverOpensAClaimedCamera()
    {
        var probes = 0;
        var cache = new CameraModeProbeCache(_ =>
        {
            probes++;
            return Found;
        });

        cache.Acquire("mf-cam-live");
        cache.Acquire("mf-cam-live");
        cache.Release("mf-cam-live");
        cache.PruneForRefresh(Array.Empty<string>());

        Assert.False(cache.TryGetOrProbe("mf-cam-live", out _));
        Assert.Equal(0, probes);

        cache.Release("mf-cam-live");
        Assert.True(cache.TryGetOrProbe("mf-cam-live", out _));
        Assert.Equal(1, probes);
    }

    [Fact]
    public void Acquire_WaitsForAnInFlightProbeOfTheSameCamera()
    {
        // Not disposed: if Join times out, the probe thread may still use them.
        var entered = new ManualResetEventSlim(false);
        var release = new ManualResetEventSlim(false);
        var cache = new CameraModeProbeCache(_ =>
        {
            entered.Set();
            release.Wait(TimeSpan.FromSeconds(5));
            return Found;
        });

        // A dedicated thread keeps this test independent of the shared thread pool,
        // which other tests can starve for seconds at the start of a run.
        var probed = false;
        var probing = new Thread(() => probed = cache.TryGetOrProbe("mf-cam", out _)) { IsBackground = true };
        probing.Start();
        Task claim;
        bool joined;
        try
        {
            Assert.True(entered.Wait(TimeSpan.FromSeconds(3)));
            claim = cache.Acquire("mf-cam");
            Assert.False(claim.IsCompleted);
            Assert.True(cache.Acquire("other-cam").IsCompleted);
        }
        finally
        {
            release.Set();
            joined = probing.Join(TimeSpan.FromSeconds(3));
        }

        Assert.True(joined);
        Assert.True(probed);
        // TryGetOrProbe completes the claim before it returns.
        Assert.True(claim.IsCompletedSuccessfully);
    }

    [Fact]
    public void PruneForRefresh_KeepsSuccessesAndDropsRemovedOrFailedProbes()
    {
        var cache = new CameraModeProbeCache(id => id == "busy"
            ? new CameraModeProbeResult(Array.Empty<CameraCaptureMode>(), unchecked((int)0x80070020))
            : Found);
        cache.TryGetOrProbe("keep", out _);
        cache.TryGetOrProbe("drop", out _);
        cache.TryGetOrProbe("busy", out _);

        cache.PruneForRefresh(new[] { "keep", "busy" });

        Assert.True(cache.TryGetCached("keep", out _));
        Assert.False(cache.TryGetCached("drop", out _));
        Assert.False(cache.TryGetCached("busy", out _));
    }

    [Fact(Timeout = 15000)]
    public async Task Hub_ListsWithoutWaitingForProbes_AndReusesCachedModes()
    {
        using var release = new ManualResetEventSlim(false);
        var probes = 0;
        var cache = new CameraModeProbeCache(_ =>
        {
            Interlocked.Increment(ref probes);
            release.Wait(TimeSpan.FromSeconds(5));
            return Found;
        });
        var enumerator = new SimulatedCameraDeviceEnumerator();
        enumerator.Add(Listed("mf-idle"));
        enumerator.Add(Listed("mf-live"));
        await cache.Acquire("mf-live");

        using var hub = new CameraDeviceHub(enumerator, new SimulatedCameraHotPlugWatcher(), cache);
        Assert.Empty(hub.FindById("mf-idle")!.Modes);

        release.Set();
        Assert.True(await WaitUntilAsync(() => hub.FindById("mf-idle")!.Modes.Count == 1));

        hub.Refresh();
        hub.Refresh();
        Assert.Single(hub.FindById("mf-idle")!.Modes);
        Assert.Empty(hub.FindById("mf-live")!.Modes);
        await Task.Delay(100);
        Assert.Equal(1, Volatile.Read(ref probes));
    }

    [Fact(Timeout = 15000)]
    public async Task Hub_RetriesAFailedProbeOnTheNextRefresh()
    {
        var probes = 0;
        var cache = new CameraModeProbeCache(_ => Interlocked.Increment(ref probes) == 1
            ? new CameraModeProbeResult(Array.Empty<CameraCaptureMode>(), unchecked((int)0x80070020))
            : Found);
        var enumerator = new SimulatedCameraDeviceEnumerator();
        enumerator.Add(Listed("mf-cam"));
        using var hub = new CameraDeviceHub(enumerator, new SimulatedCameraHotPlugWatcher(), cache);
        Assert.True(await WaitUntilAsync(() => hub.FindById("mf-cam")!.ModeProbeHResult is not null));

        hub.Refresh();

        Assert.True(await WaitUntilAsync(() => hub.FindById("mf-cam")!.Modes.Count == 1));
        Assert.Null(hub.FindById("mf-cam")!.ModeProbeHResult);
    }

    [Fact(Timeout = 15000)]
    public async Task Pump_OpensAfterBackgroundProbe_AndClaimsTheCameraWhileLive()
    {
        var cache = new CameraModeProbeCache(_ => Found);
        var enumerator = new SimulatedCameraDeviceEnumerator();
        var device = Listed("mf-cam");
        enumerator.Add(device);
        using var hub = new CameraDeviceHub(enumerator, new SimulatedCameraHotPlugWatcher(), cache);
        var graph = new PreviewLayerGraph();
        var camera = graph.AddFromCatalog(PreviewLayerKind.CameraStub);
        CameraLayerBinder.BindListedDevice(camera, device);
        await using var pump = new CameraLayerCapturePump(graph, hub, new FakeCameraCaptureSourceFactory());

        await pump.StartAsync(new PrivacyGate(), new CopyAccounting());

        Assert.True(await WaitUntilAsync(() => camera.HasLiveCapture));
        Assert.True(cache.IsActive("mf-cam"));

        await pump.StopAsync();
        Assert.False(cache.IsActive("mf-cam"));
    }

    private static CameraDeviceInfo Listed(string id) => new(
        id,
        "Test camera",
        CameraDeviceKind.Webcam,
        IsUvcClassCompliant: true,
        Modes: Array.Empty<CameraCaptureMode>(),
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
