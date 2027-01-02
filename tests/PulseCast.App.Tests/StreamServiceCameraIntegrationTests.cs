using System.Diagnostics;
using PulseCast.App.Capture;
using PulseCast.App.Capture.Camera;
using PulseCast.App.Models;
using PulseCast.App.Services;
using PulseCast.App.Tests.Fakes;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>
/// StreamService wiring for Milestone 3.2: simulated cameras + stub FFmpeg.
/// No real UVC device, GPU encode, or RTMPS ingest.
/// </summary>
public class StreamServiceCameraIntegrationTests
{
    [Fact(Timeout = 20000)]
    public async Task StartAsync_BoundCamera_PublishesSimulatedFramesToPipe()
    {
        var stub = CreateStubFfmpeg(out var dir);
        var clients = new List<Stream>();
        StreamService? service = null;
        FakeVideoCaptureSource? video = null;
        CaptureSession? session = null;
        CameraDeviceHub? hub = null;
        try
        {
            var enumerator = new SimulatedCameraDeviceEnumerator();
            enumerator.Add(SmallWebcam());
            hub = new CameraDeviceHub(enumerator, new SimulatedCameraHotPlugWatcher());
            var factory = new FakeCameraCaptureSourceFactory(61, 62, 63);
            video = new FakeVideoCaptureSource(8, 8, 6, 7, 8, interval: TimeSpan.FromMilliseconds(10));
            session = new CaptureSession(video, null, null);
            service = CreateService(stub, clients, hub, factory);
            service.Layouts.Apply(NamedLayoutKind.Camera);

            await service.StartAsync(CaptureConfig(8, 8), captureSession: session, ownsCaptureSession: false);
            Assert.Equal(StreamStatus.Running, service.Status);
            Assert.Same(service.PhoneCamera.Feed, session.PhoneAudio);

            var frame = await ReadUntilAsync(clients[0], f => f[0] == 61 && f[1] == 62 && f[2] == 63);
            Assert.Equal(61, frame[0]);
            Assert.True(service.Preview.TryGetLatest(out var preview, out _, out _));
            Assert.Equal(61, preview[0]);

            service.PrivacyOff();
            Assert.True(service.Preview.IsPrivacyCoverVisible);
            Assert.False(service.Preview.TryGetLatest(out _, out _, out _));

            await service.StopAsync();
            Assert.Equal(StreamStatus.Stopped, service.Status);
        }
        finally
        {
            await DisposeQuietly(service, session, video, hub, clients, dir);
        }
    }

    [Fact(Timeout = 20000)]
    public async Task StartAsync_FactoryFallback_KeepsStubPixels_WhenOpenReturnsNull()
    {
        var stub = CreateStubFfmpeg(out var dir);
        var clients = new List<Stream>();
        StreamService? service = null;
        FakeVideoCaptureSource? video = null;
        CaptureSession? session = null;
        CameraDeviceHub? hub = null;
        try
        {
            var enumerator = new SimulatedCameraDeviceEnumerator();
            enumerator.Add(SmallWebcam());
            hub = new CameraDeviceHub(enumerator, new SimulatedCameraHotPlugWatcher());
            var factory = new FakeCameraCaptureSourceFactory { FailOpen = true };
            video = new FakeVideoCaptureSource(8, 8, 6, 7, 8, interval: TimeSpan.FromMilliseconds(10));
            session = new CaptureSession(video, null, null);
            service = CreateService(stub, clients, hub, factory);
            service.Layouts.Apply(NamedLayoutKind.Camera);
            var camera = Assert.Single(service.Layers.Layers, l => l.Kind == PreviewLayerKind.CameraStub);
            camera.StubB = 80;
            camera.StubG = 81;
            camera.StubR = 82;

            await service.StartAsync(CaptureConfig(8, 8), captureSession: session, ownsCaptureSession: false);
            var frame = await ReadUntilAsync(clients[0], f => f[0] == 80 && f[1] == 81 && f[2] == 82);
            Assert.Equal(80, frame[0]);
            Assert.Contains("Acme UVC", service.Layouts.HonestyNote, StringComparison.Ordinal);

            await service.StopAsync();
        }
        finally
        {
            await DisposeQuietly(service, session, video, hub, clients, dir);
        }
    }

    private static CameraDeviceInfo SmallWebcam() => new(
        "sim-small-cam",
        "Acme UVC",
        CameraDeviceKind.Webcam,
        IsUvcClassCompliant: true,
        Modes: new[] { new CameraCaptureMode(8, 8, 30, "YUY2") },
        VendorHonestyNote: string.Empty);

    private static StreamConfig CaptureConfig(int width, int height) => new()
    {
        ServerUrl = "rtmp://localhost/live",
        StreamKey = "unit-test-key",
        Encoder = EncoderLabels.Windows,
        ResolvedFfmpegEncoder = "h264_mf",
        BitrateKbps = 2500,
        InputKind = CaptureInputKind.WindowsCapture,
        CaptureWidth = width,
        CaptureHeight = height,
        CaptureFrameRate = 30
    };

    private static StreamService CreateService(
        string stub,
        List<Stream> clients,
        CameraDeviceHub hub,
        ICameraCaptureSourceFactory factory)
    {
        return new StreamService(
            info =>
            {
                foreach (var arg in info.ArgumentList)
                {
                    if (arg.Contains("pulsecast-v-", StringComparison.Ordinal) ||
                        arg.Contains("pulsecast-a-", StringComparison.Ordinal))
                    {
                        clients.Add(PipeTestIo.Connect(arg));
                    }
                }

                if (clients.Count < 2)
                {
                    throw new InvalidOperationException(
                        "Capture pipe paths were not present on the stub FFmpeg argument list.");
                }

                return CreateIdleProcess();
            },
            hub,
            factory)
        {
            FfmpegPath = stub,
            GracefulQuitDeadline = TimeSpan.FromMilliseconds(200),
            ForcedExitDeadline = TimeSpan.FromSeconds(2),
            DrainDeadline = TimeSpan.FromMilliseconds(200)
        };
    }

    private static Process CreateIdleProcess()
    {
        var startInfo = new ProcessStartInfo
        {
            UseShellExecute = false,
            CreateNoWindow = true
        };

        if (OperatingSystem.IsWindows())
        {
            startInfo.FileName = "cmd.exe";
            startInfo.Arguments = "/c ping 127.0.0.1 -n 30 > nul";
        }
        else
        {
            startInfo.FileName = "/bin/sleep";
            startInfo.ArgumentList.Add("30");
        }

        return new Process { StartInfo = startInfo, EnableRaisingEvents = true };
    }

    private static string CreateStubFfmpeg(out string directory)
    {
        directory = Path.Combine(Path.GetTempPath(), "pulsecast-ffmpeg-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "ffmpeg.exe");
        File.WriteAllText(path, "stub");
        return path;
    }

    private static async Task<byte[]> ReadUntilAsync(Stream client, Func<byte[], bool> predicate)
    {
        var budget = new PipeTestIo.ReadBudget(TimeSpan.FromSeconds(4));
        while (true)
        {
            var frame = new byte[8 * 8 * 4];
            var remaining = budget.Next();
            if (remaining <= TimeSpan.Zero)
            {
                break;
            }

            Assert.Equal(frame.Length, await PipeTestIo.ReadExactAsync(client, frame, remaining));
            if (predicate(frame))
            {
                return frame;
            }
        }

        throw new TimeoutException("Encode pipe never published the expected camera pixels.");
    }

    private static async Task DisposeQuietly(
        StreamService? service,
        CaptureSession? session,
        FakeVideoCaptureSource? video,
        CameraDeviceHub? hub,
        List<Stream> clients,
        string dir)
    {
        if (service is not null)
        {
            try
            {
                var dispose = service.DisposeAsync().AsTask();
                await Task.WhenAny(dispose, Task.Delay(TimeSpan.FromSeconds(5)));
            }
            catch
            {
                // Best-effort teardown.
            }
        }

        if (session is not null)
        {
            try { await session.DisposeAsync(); } catch { /* ignore */ }
        }

        if (video is not null)
        {
            try { await video.DisposeAsync(); } catch { /* ignore */ }
        }

        hub?.Dispose();

        foreach (var client in clients)
        {
            PipeTestIo.Close(client);
        }

        try { Directory.Delete(dir, recursive: true); } catch { /* ignore */ }
    }
}
