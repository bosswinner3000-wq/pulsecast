using PulseCast.App.Capture.Camera;
using Xunit;

namespace PulseCast.App.Tests;

public class CameraListingTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    [Fact]
    public void Labels_KeepPlainFormWhenUnique()
    {
        var modes = new[] { Mode(30, "MJPG"), Mode(60, "MJPG") };
        Assert.Equal(new[] { "1080p · 30 fps", "1080p · 60 fps" }, CameraModeLabels.Build(modes));
    }

    [Fact]
    public void Labels_DistinguishFractionalRatesAndFormats()
    {
        var modes = new[]
        {
            Mode(30, "MJPG", 30000, 1001),
            Mode(30, "MJPG", 30, 1),
            Mode(30, "YUY2", 30, 1),
            Mode(60, "NV12"),
            Mode(60, "YUY2"),
            Mode(24, "NV12", 24000, 1001),
            Mode(24, "NV12", 24, 1)
        };

        Assert.Equal(
            new[]
            {
                "1080p · 29.97 fps (JPEG)",
                "1080p · 30 fps (JPEG)",
                "1080p · 30 fps (YUY2)",
                "1080p · 60 fps (NV12)",
                "1080p · 60 fps (YUY2)",
                "1080p · 23.98 fps",
                "1080p · 24 fps"
            },
            CameraModeLabels.Build(modes));
    }

    [Fact]
    public void Labels_NumberModesThatStillLookAlike()
    {
        var modes = new[] { Mode(30, "MJPG"), Mode(30, "MJPEG"), Mode(30, "MJPG", 60, 2), Mode(30, "MJPG", 30001, 1000) };
        var labels = CameraModeLabels.Build(modes);
        Assert.Equal(modes.Length, labels.Distinct().Count());
    }

    [Fact(Timeout = 20000)]
    public async Task BackgroundListing_DoesNotBlockConstruction()
    {
        using var gate = new ManualResetEventSlim();
        var enumerator = new ScriptedEnumerator(() =>
        {
            gate.Wait(Limit);
            return true;
        });
        using var hub = Hub(enumerator);
        var changed = 0;
        hub.Changed += () => Interlocked.Increment(ref changed);

        Assert.True(hub.IsListing);
        Assert.Empty(hub.Devices);

        gate.Set();
        await hub.InitialListing.WaitAsync(Limit);
        Assert.False(hub.IsListing);
        Assert.Single(hub.Devices);
        Assert.Equal(1, enumerator.Calls);
        Assert.Equal(1, changed);
    }

    [Theory(Timeout = 20000)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BackgroundListing_RetriesOnceAfterFailure(bool throws)
    {
        var attempt = 0;
        var enumerator = new ScriptedEnumerator(() => ++attempt > 1) { ThrowOnFailure = throws };
        using var hub = Hub(enumerator);

        await hub.InitialListing.WaitAsync(Limit);

        Assert.Equal(2, enumerator.Calls);
        Assert.Single(hub.Devices);
        Assert.False(hub.IsListing);
    }

    [Theory(Timeout = 20000)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BackgroundListing_StopsAfterOneRetry(bool throws)
    {
        var enumerator = new ScriptedEnumerator(() => false) { ThrowOnFailure = throws };
        using var hub = Hub(enumerator);

        await hub.InitialListing.WaitAsync(Limit);

        Assert.Equal(2, enumerator.Calls);
        Assert.Empty(hub.Devices);
        Assert.False(hub.IsListing);
    }

    [Fact(Timeout = 20000)]
    public async Task BackgroundListing_DisposeDuringListingDropsResult()
    {
        using var gate = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var enumerator = new ScriptedEnumerator(() =>
        {
            entered.TrySetResult();
            gate.Wait(Limit);
            return true;
        });
        var hub = Hub(enumerator);
        var changed = false;
        hub.Changed += () => changed = true;
        await entered.Task.WaitAsync(Limit);

        hub.Dispose();
        gate.Set();
        await hub.InitialListing.WaitAsync(Limit);

        Assert.Empty(hub.Devices);
        Assert.False(changed);
    }

    private static CameraDeviceHub Hub(ICameraDeviceEnumerator enumerator) =>
        new(enumerator, new SimulatedCameraHotPlugWatcher(), null, TimeSpan.FromMilliseconds(1));

    private static CameraCaptureMode Mode(int fps, string subtype, uint numerator = 0, uint denominator = 0) =>
        new(1920, 1080, fps, subtype, numerator, denominator);

    internal static CameraDeviceInfo Device(params CameraCaptureMode[] modes) =>
        new("cam", "Acme UVC", CameraDeviceKind.Webcam, true, modes, string.Empty);

    internal sealed class ScriptedEnumerator : ICameraDeviceEnumerator, ICameraListingStatus
    {
        private readonly Func<bool> _succeeds;
        private int _calls;

        public ScriptedEnumerator(Func<bool> succeeds) => _succeeds = succeeds;

        public bool ThrowOnFailure { get; init; }
        public int Calls => Volatile.Read(ref _calls);
        public bool LastListingFailed { get; private set; }
        public string BackendDescription => "scripted";

        public IReadOnlyList<CameraDeviceInfo> Enumerate()
        {
            Interlocked.Increment(ref _calls);
            LastListingFailed = !_succeeds();
            if (LastListingFailed && ThrowOnFailure)
            {
                throw new InvalidOperationException("listing failed");
            }

            return LastListingFailed ? Array.Empty<CameraDeviceInfo>() : new[] { Device(Mode(30, "MJPG")) };
        }
    }
}
