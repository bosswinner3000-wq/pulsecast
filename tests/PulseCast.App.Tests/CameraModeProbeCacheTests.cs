using PulseCast.App.Capture.Camera;
using Xunit;

namespace PulseCast.App.Tests;

public class CameraModeProbeCacheTests
{
    [Fact]
    public void GetOrProbe_CachesTheResultAndSkipsASecondProbe()
    {
        var probes = 0;
        var mode = new CameraCaptureMode(8, 8, 30, "YUY2");
        var cache = new CameraModeProbeCache(_ =>
        {
            probes++;
            return new CameraModeProbeResult(new[] { mode }, null);
        });

        var first = cache.GetOrProbe("mf-cam-1");
        var second = cache.GetOrProbe("mf-cam-1");

        Assert.Equal(1, probes);
        Assert.Same(first.Modes, second.Modes);
        Assert.True(cache.TryGetCached("mf-cam-1", out var cached));
        Assert.Equal(mode.IdentityKey, Assert.Single(cached.Modes).IdentityKey);
    }

    [Fact]
    public void GetOrProbe_NeverOpensAnActiveCamera()
    {
        var probes = 0;
        var cache = new CameraModeProbeCache(_ =>
        {
            probes++;
            return new CameraModeProbeResult(
                new[] { new CameraCaptureMode(8, 8, 30, "YUY2") },
                null);
        });

        cache.SetActive("mf-cam-live", true);
        var result = cache.GetOrProbe("mf-cam-live");

        Assert.Equal(0, probes);
        Assert.Empty(result.Modes);
        Assert.Null(result.FailureHResult);
    }

    [Fact]
    public void RetainOnly_DropsModesForRemovedDevices()
    {
        var cache = new CameraModeProbeCache(id =>
            new CameraModeProbeResult(new[] { new CameraCaptureMode(8, 8, 30, "YUY2") }, null));
        cache.GetOrProbe("keep");
        cache.GetOrProbe("drop");

        cache.RetainOnly(new[] { "keep" });

        Assert.True(cache.TryGetCached("keep", out _));
        Assert.False(cache.TryGetCached("drop", out _));
    }

    [Fact(Timeout = 15000)]
    public async Task Hub_EnrichesModesInTheBackground_AndSkipsActiveDevices()
    {
        var probes = 0;
        var mode = new CameraCaptureMode(8, 8, 30, "YUY2");
        var cache = new CameraModeProbeCache(id =>
        {
            Interlocked.Increment(ref probes);
            Thread.Sleep(20);
            return new CameraModeProbeResult(new[] { mode }, FailureHResult: null);
        });
        var enumerator = new RecordingEnumerator(new[]
        {
            new CameraDeviceInfo(
                "mf-idle",
                "Idle cam",
                CameraDeviceKind.Webcam,
                IsUvcClassCompliant: true,
                Modes: Array.Empty<CameraCaptureMode>(),
                VendorHonestyNote: string.Empty,
                IsMediaFoundationSymbolicLink: true),
            new CameraDeviceInfo(
                "mf-live",
                "Live cam",
                CameraDeviceKind.Webcam,
                IsUvcClassCompliant: true,
                Modes: Array.Empty<CameraCaptureMode>(),
                VendorHonestyNote: string.Empty,
                IsMediaFoundationSymbolicLink: true),
            new CameraDeviceInfo(
                "deviceinfo-id",
                "Fallback cam",
                CameraDeviceKind.Webcam,
                IsUvcClassCompliant: true,
                Modes: Array.Empty<CameraCaptureMode>(),
                VendorHonestyNote: string.Empty,
                IsMediaFoundationSymbolicLink: false)
        });
        cache.SetActive("mf-live", true);
        using var hub = new CameraDeviceHub(enumerator, new SimulatedCameraHotPlugWatcher(), cache);

        Assert.True(await WaitUntilAsync(() =>
            hub.FindById("mf-idle") is { Modes.Count: > 0 } && probes >= 1));

        Assert.Equal(mode.IdentityKey, hub.FindById("mf-idle")!.Modes[0].IdentityKey);
        Assert.Empty(hub.FindById("mf-live")!.Modes);
        Assert.Empty(hub.FindById("deviceinfo-id")!.Modes);
        Assert.Equal(1, probes);
        Assert.True(cache.TryGetCached("mf-idle", out _));
        Assert.False(cache.TryGetCached("deviceinfo-id", out _));
    }

    private static async Task<bool> WaitUntilAsync(Func<bool> predicate, int timeoutMs = 3000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < deadline)
        {
            if (predicate())
            {
                return true;
            }

            await Task.Delay(20);
        }

        return predicate();
    }

    private sealed class RecordingEnumerator : ICameraDeviceEnumerator
    {
        private readonly IReadOnlyList<CameraDeviceInfo> _devices;

        public RecordingEnumerator(IReadOnlyList<CameraDeviceInfo> devices) => _devices = devices;

        public string BackendDescription => "probe-cache test enumerator";

        public IReadOnlyList<CameraDeviceInfo> Enumerate() => _devices;
    }
}
