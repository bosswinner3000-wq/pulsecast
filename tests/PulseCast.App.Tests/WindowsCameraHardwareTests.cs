using PulseCast.App.Capture;
using PulseCast.App.Capture.Camera;
using Xunit;
using Xunit.Abstractions;

namespace PulseCast.App.Tests;

public class WindowsCameraHardwareTests
{
    private readonly ITestOutputHelper _output;

    public WindowsCameraHardwareTests(ITestOutputHelper output) => _output = output;

    [Fact(Timeout = 30000)]
    public async Task LiveCamera_DeliversBgraFramesStopsAndReopens_WhenHardwareOptInIsSet()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("PULSECAST_LIVE_CAMERA_TEST"), "1", StringComparison.Ordinal))
        {
            return;
        }

        using var hub = CreateHub();
        var device = await FirstProbedDeviceAsync(hub);
        _output.WriteLine(hub.BackendDescription);
        Assert.True(device is not null, "No Windows camera was found.");
        var mode = CameraCaptureMode.AutoPick(device.Modes);
        _output.WriteLine($"Opening {device.PlainName} at {mode.DisplayLabel} ({mode.BasicFormatLabel})");

        using var first = await CaptureOneFrameAsync(device, mode);
        AssertFrame(first);
        using var reopened = await CaptureOneFrameAsync(device, mode);
        AssertFrame(reopened);

        var alternate = device.Modes.FirstOrDefault(m =>
            !string.Equals(m.IdentityKey, mode.IdentityKey, StringComparison.Ordinal));
        if (alternate is not null)
        {
            _output.WriteLine($"Opening non-default mode {alternate.DisplayLabel} ({alternate.BasicFormatLabel})");
            using var other = await CaptureOneFrameAsync(device, alternate);
            AssertFrame(other);
        }
    }

    [Fact(Timeout = 30000)]
    public async Task LiveCameraLayerPump_CopiesRealFramesOntoBoundLayer_WhenHardwareOptInIsSet()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("PULSECAST_LIVE_CAMERA_TEST"), "1", StringComparison.Ordinal))
        {
            return;
        }

        using var hub = CreateHub();
        var device = await FirstProbedDeviceAsync(hub);
        Assert.True(device is not null, "No Windows camera was found.");
        var mode = CameraCaptureMode.AutoPick(device.Modes);
        var graph = new PreviewLayerGraph();
        var layer = graph.AddFromCatalog(PreviewLayerKind.CameraStub);
        CameraLayerBinder.Bind(layer, device, mode);
        await using var pump = new CameraLayerCapturePump(graph, hub, new WindowsCameraCaptureSourceFactory());

        await pump.StartAsync(new PrivacyGate(), new CopyAccounting());

        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (DateTime.UtcNow < deadline && !layer.HasLiveCapture)
        {
            await Task.Delay(25);
        }

        _output.WriteLine(layer.HonestyNote);
        Assert.True(layer.HasLiveCapture, "The app camera-layer pump did not publish a real frame.");
        await pump.StopAsync();
        Assert.False(layer.HasLiveCapture);
    }

    [Fact(Timeout = 30000)]
    public async Task LiveCameraLayerPump_StaStartAndStop_DeliversFrame_WhenHardwareOptInIsSet()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("PULSECAST_LIVE_CAMERA_TEST"), "1", StringComparison.Ordinal))
        {
            return;
        }

        using var hub = CreateHub();
        var device = await FirstProbedDeviceAsync(hub);
        Assert.True(device is not null, "No Windows camera was found.");
        var mode = CameraCaptureMode.AutoPick(device.Modes);
        var graph = new PreviewLayerGraph();
        var layer = graph.AddFromCatalog(PreviewLayerKind.CameraStub);
        CameraLayerBinder.Bind(layer, device, mode);
        await using var pump = new CameraLayerCapturePump(graph, hub, new WindowsCameraCaptureSourceFactory());
        using var started = new ManualResetEventSlim(false);
        using var stopRequested = new ManualResetEventSlim(false);
        using var stopped = new ManualResetEventSlim(false);
        Exception? threadFault = null;
        var thread = new Thread(() =>
        {
            try
            {
                pump.StartAsync(new PrivacyGate(), new CopyAccounting()).GetAwaiter().GetResult();
                started.Set();
                stopRequested.Wait(TimeSpan.FromSeconds(20));
                pump.StopAsync().GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                threadFault = ex;
                started.Set();
            }
            finally
            {
                stopped.Set();
            }
        });
        thread.IsBackground = true;
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(started.Wait(TimeSpan.FromSeconds(20)), "STA camera pump start timed out.");
        Assert.True(threadFault is null, threadFault?.ToString());

        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (DateTime.UtcNow < deadline && !layer.HasLiveCapture && threadFault is null)
        {
            await Task.Delay(25);
        }

        var receivedFrame = layer.HasLiveCapture;
        stopRequested.Set();
        Assert.True(stopped.Wait(TimeSpan.FromSeconds(20)), "STA camera pump stop timed out.");
        Assert.True(threadFault is null, threadFault?.ToString());
        Assert.True(receivedFrame, "The STA-started pump did not publish a real frame.");
        _output.WriteLine("STA start and stop completed with a live Media Foundation frame.");
    }

    private static CameraDeviceHub CreateHub() => new(
        new WindowsCameraDeviceEnumerator(),
        new SimulatedCameraHotPlugWatcher(),
        new CameraModeProbeCache());

    private static async Task<CameraDeviceInfo?> FirstProbedDeviceAsync(CameraDeviceHub hub)
    {
        var deadline = DateTime.UtcNow.AddSeconds(8);
        while (DateTime.UtcNow < deadline
               && hub.Devices.FirstOrDefault() is { Modes.Count: 0, ModeProbeHResult: null })
        {
            await Task.Delay(25);
        }

        var device = hub.Devices.FirstOrDefault();
        if (device is { Modes.Count: 0 })
        {
            var reason = device.ModeProbeHResult is int hr ? $"0x{hr:X8}" : "no error code";
            Assert.Fail($"{device.PlainName} reported no modes ({reason}).");
        }

        return device;
    }

    private async Task<VideoFrameSample> CaptureOneFrameAsync(CameraDeviceInfo device, CameraCaptureMode mode)
    {
        await using var source = Assert.IsAssignableFrom<IVideoCaptureSource>(
            new WindowsCameraCaptureSourceFactory().TryOpen(device, mode));
        using var queue = new BoundedSampleQueue<VideoFrameSample>(2);
        var privacy = new PrivacyGate();
        var copies = new CopyAccounting();
        await source.StartAsync(queue, privacy, copies, CancellationToken.None);

        VideoFrameSample? frame = null;
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (DateTime.UtcNow < deadline && frame is null)
        {
            if (queue.TryDequeue(out var next))
            {
                frame = next;
                break;
            }

            await Task.Delay(25);
        }

        Assert.True(frame is not null, $"No live camera frame arrived. Source closed: {source.IsClosed}.");
        await source.StopAsync();
        Assert.True(source.IsClosed);
        _output.WriteLine($"Received {frame.Width}x{frame.Height} BGRA frame ({frame.ByteLength} bytes) and released the camera.");
        return frame;
    }

    private static void AssertFrame(VideoFrameSample frame)
    {
        Assert.Equal(frame.ByteLength, frame.Bgra.Length);
        Assert.True(frame.Width > 0 && frame.Height > 0);
        Assert.Equal(255, frame.Bgra[3]);
    }
}
