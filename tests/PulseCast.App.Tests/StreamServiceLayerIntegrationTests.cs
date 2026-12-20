using System.Diagnostics;
using System.IO.Pipes;
using PulseCast.App.Capture;
using PulseCast.App.Models;
using PulseCast.App.Services;
using PulseCast.App.Tests.Fakes;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>
/// StreamService session wiring: fake capture + stub FFmpeg process + M2.2 layers.
/// No real encoder, RTMP ingest, or Dell display.
/// </summary>
public class StreamServiceLayerIntegrationTests
{
    [Fact(Timeout = 20000)]
    public async Task StartAsync_FakeCapture_PublishesOverlayToPipeAndPreview()
    {
        var stub = CreateStubFfmpeg(out var dir);
        var clients = new List<NamedPipeClientStream>();
        StreamService? service = null;
        FakeVideoCaptureSource? video = null;
        CaptureSession? session = null;
        try
        {
            video = new FakeVideoCaptureSource(8, 8, 6, 7, 8, interval: TimeSpan.FromMilliseconds(10));
            session = new CaptureSession(video, null, null);
            service = CreateService(stub, clients);

            service.Layers.AddFromCatalog(PreviewLayerKind.CameraStub);
            var cam = service.Layers.Selected!;
            cam.X = 0.5f;
            cam.Y = 0.5f;
            cam.Width = 0.5f;
            cam.Height = 0.5f;
            cam.StubB = 90;
            cam.StubG = 91;
            cam.StubR = 92;

            var config = CaptureConfig(8, 8);
            await service.StartAsync(config, captureSession: session, ownsCaptureSession: false);
            Assert.Equal(StreamStatus.Running, service.Status);
            Assert.True(clients.Count >= 1);

            var frame = new byte[8 * 8 * 4];
            Assert.Equal(frame.Length, await PipeTestIo.ReadExactAsync(clients[0], frame, TimeSpan.FromSeconds(4)));
            Assert.Equal(6, frame[0]);
            var i = SyntheticFrames.PixelIndex(8, 7, 7);
            Assert.Equal(90, frame[i]);
            Assert.Equal(91, frame[i + 1]);
            Assert.Equal(92, frame[i + 2]);

            Assert.True(service.Preview.TryGetLatest(out var preview, out var w, out var h));
            Assert.Equal(8, w);
            Assert.Equal(8, h);
            Assert.Equal(frame[i], preview[i]);

            service.PrivacyOff();
            Assert.True(service.Preview.IsPrivacyCoverVisible);
            Assert.False(service.Preview.TryGetLatest(out _, out _, out _));

            await service.StopAsync();
            Assert.Equal(StreamStatus.Stopped, service.Status);
            Assert.Single(service.Layers.Layers);
        }
        finally
        {
            await DisposeQuietly(service, session, video, clients, dir);
        }
    }

    [Fact(Timeout = 20000)]
    public async Task RunningSession_HealthMonitorStillWarns_WhileLayersStayOnGraph()
    {
        var stub = CreateStubFfmpeg(out var dir);
        var clients = new List<NamedPipeClientStream>();
        StreamService? service = null;
        FakeVideoCaptureSource? video = null;
        CaptureSession? session = null;
        try
        {
            video = new FakeVideoCaptureSource(4, 4, 1, 2, 3);
            session = new CaptureSession(video, null, null);
            service = CreateService(stub, clients);
            service.Layers.AddFromCatalog(PreviewLayerKind.Text);

            await service.StartAsync(CaptureConfig(4, 4), captureSession: session, ownsCaptureSession: false);
            Assert.Equal(StreamStatus.Running, service.Status);

            for (var i = 0; i < StreamHealthMonitor.DefaultWarmupSamples; i++)
            {
                Assert.False(service.HealthMonitor.Observe(Snap(10, "0.40x")).Changed);
            }

            Assert.False(service.HealthMonitor.Observe(Snap(10, "0.40x")).Changed);
            Assert.False(service.HealthMonitor.Observe(Snap(10, "0.40x")).Changed);
            var third = service.HealthMonitor.Observe(Snap(10, "0.40x"));
            Assert.True(third.Changed);
            Assert.Equal(StreamHealthKind.EncoderOverload, third.Warning!.Kind);
            Assert.Single(service.Layers.Layers);
            Assert.Equal(PreviewLayerKind.Text, service.Layers.Layers[0].Kind);

            await service.StopAsync();
            Assert.Equal(StreamStatus.Stopped, service.Status);
        }
        finally
        {
            await DisposeQuietly(service, session, video, clients, dir);
        }
    }

    [Fact]
    public void IdlePrivacyOff_ClearsPreview_WithoutDroppingLayers()
    {
        var service = new StreamService();
        service.Layers.AddFromCatalog(PreviewLayerKind.Image);
        service.Preview.Publish(SyntheticFrames.Solid(2, 2, 1, 2, 3), 2, 2);

        service.PrivacyOff();

        Assert.True(service.Preview.IsPrivacyCoverVisible);
        Assert.False(service.Preview.TryGetLatest(out _, out _, out _));
        Assert.Single(service.Layers.Layers);
        Assert.Equal(StreamStatus.Stopped, service.Status);
    }

    private static StreamConfig CaptureConfig(int width, int height) => new()
    {
        ServerUrl = "rtmp://localhost/live",
        StreamKey = "unit-test-key",
        Encoder = EncoderLabels.X264,
        ResolvedFfmpegEncoder = "libx264",
        BitrateKbps = 2500,
        InputKind = CaptureInputKind.WindowsCapture,
        CaptureWidth = width,
        CaptureHeight = height,
        CaptureFrameRate = 30
    };

    private static StreamService CreateService(string stub, List<NamedPipeClientStream> clients)
    {
        return new StreamService(info =>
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
        })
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

    private static FfmpegProgressSnapshot Snap(double fps, string speed)
    {
        return FfmpegProgressSnapshot.FromDictionary(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["fps"] = fps.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture),
            ["speed"] = speed,
            ["drop_frames"] = "0",
            ["progress"] = "continue"
        });
    }

    private static async Task DisposeQuietly(
        StreamService? service,
        CaptureSession? session,
        FakeVideoCaptureSource? video,
        List<NamedPipeClientStream> clients,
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

        foreach (var client in clients)
        {
            try { await client.DisposeAsync(); } catch { /* ignore */ }
        }

        try { Directory.Delete(dir, recursive: true); } catch { /* ignore */ }
    }
}
