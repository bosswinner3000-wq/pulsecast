using System.Diagnostics;
using PulseCast.App.Capture;
using PulseCast.App.Models;
using PulseCast.App.Services;
using PulseCast.App.Tests.Fakes;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>
/// StreamService session wiring: fake capture + stub FFmpeg + Milestone 3.1 layouts.
/// No real encoder, RTMP ingest, or Dell display.
/// </summary>
public class StreamServiceLayoutIntegrationTests
{
    [Fact(Timeout = 20000)]
    public async Task StartAsync_ScreenAndCameraLayout_PublishesPlaceholderToPipe()
    {
        var stub = CreateStubFfmpeg(out var dir);
        var clients = new List<Stream>();
        StreamService? service = null;
        FakeVideoCaptureSource? video = null;
        CaptureSession? session = null;
        try
        {
            video = new FakeVideoCaptureSource(8, 8, 6, 7, 8, interval: TimeSpan.FromMilliseconds(10));
            session = new CaptureSession(video, null, null);
            service = CreateService(stub, clients);
            service.Layouts.Apply(NamedLayoutKind.ScreenAndCamera);
            var camera = Assert.Single(service.Layers.Layers, l => l.Kind == PreviewLayerKind.CameraStub);
            camera.StubB = 90;
            camera.StubG = 91;
            camera.StubR = 92;

            await service.StartAsync(CaptureConfig(8, 8), captureSession: session, ownsCaptureSession: false);
            Assert.Equal(StreamStatus.Running, service.Status);
            Assert.True(clients.Count >= 1);

            var frame = new byte[8 * 8 * 4];
            Assert.Equal(frame.Length, await PipeTestIo.ReadExactAsync(clients[0], frame, TimeSpan.FromSeconds(4)));
            Assert.Equal(6, frame[0]);
            var pip = SyntheticFrames.LastPixelInsideLayer(8, 8, camera.X, camera.Y, camera.Width, camera.Height);
            Assert.Equal(90, frame[pip]);
            Assert.Equal(6, frame[SyntheticFrames.PixelIndex(8, 7, 7)]);
            Assert.True(service.Preview.TryGetLatest(out var preview, out _, out _));
            Assert.Equal(frame[pip], preview[pip]);

            service.Layouts.Apply(NamedLayoutKind.Screen);
            var deadline = DateTime.UtcNow.AddSeconds(3);
            var hidden = false;
            while (DateTime.UtcNow < deadline)
            {
                var next = new byte[8 * 8 * 4];
                var remaining = deadline - DateTime.UtcNow;
                if (remaining <= TimeSpan.Zero)
                {
                    break;
                }

                var read = await PipeTestIo.ReadExactAsync(clients[0], next, remaining);
                Assert.Equal(next.Length, read);
                if (next[pip] == 6)
                {
                    hidden = true;
                    break;
                }
            }

            Assert.True(hidden, "Screen layout did not hide the camera placeholder on the encode pipe.");
            Assert.Equal(NamedLayoutKind.Screen, service.Layouts.Current);

            service.PrivacyOff();
            Assert.True(service.Preview.IsPrivacyCoverVisible);
            service.Layouts.Apply(NamedLayoutKind.Camera);
            Assert.True(service.Preview.IsPrivacyCoverVisible);
            Assert.False(service.Preview.TryGetLatest(out _, out _, out _));

            await service.StopAsync();
            Assert.Equal(StreamStatus.Stopped, service.Status);
            Assert.Equal(NamedLayoutKind.Camera, service.Layouts.Current);
        }
        finally
        {
            await DisposeQuietly(service, session, video, clients, dir);
        }
    }

    [Fact(Timeout = 20000)]
    public async Task StartAsync_LayoutSwitch_KeepsPortraitCanvasAndLandscapePipe()
    {
        var stub = CreateStubFfmpeg(out var dir);
        var clients = new List<Stream>();
        StreamService? service = null;
        FakeVideoCaptureSource? video = null;
        CaptureSession? session = null;
        try
        {
            video = new FakeVideoCaptureSource(16, 8, 6, 7, 8, interval: TimeSpan.FromMilliseconds(10));
            session = new CaptureSession(video, null, null);
            service = CreateService(stub, clients);
            service.Vertical.Enabled = true;
            service.Vertical.SetCrop(0.05f, 0f, 0.05f, 0f);
            service.Layouts.Apply(NamedLayoutKind.ScreenAndCamera);

            await service.StartAsync(CaptureConfig(16, 8), captureSession: session, ownsCaptureSession: false);
            var frame = new byte[16 * 8 * 4];
            Assert.Equal(frame.Length, await PipeTestIo.ReadExactAsync(clients[0], frame, TimeSpan.FromSeconds(4)));
            Assert.True(service.Preview.TryGetLatest(out var landscape, out var lw, out var lh));
            Assert.Equal(16, lw);
            Assert.Equal(8, lh);
            Assert.Equal(frame, landscape);

            var deadline = DateTime.UtcNow.AddSeconds(3);
            while (DateTime.UtcNow < deadline && !service.VerticalPreview.TryGetLatest(out _, out _, out _))
            {
                var scratch = new byte[frame.Length];
                var remaining = deadline - DateTime.UtcNow;
                if (remaining <= TimeSpan.Zero)
                {
                    break;
                }

                Assert.Equal(scratch.Length, await PipeTestIo.ReadExactAsync(clients[0], scratch, remaining));
            }

            Assert.True(service.VerticalPreview.TryGetLatest(out var portrait, out var pw, out var ph), "Portrait preview was not published before the wait deadline.");
            Assert.Equal(1080, pw);
            Assert.Equal(1920, ph);
            Assert.Equal(1080 * 1920 * 4, portrait.Length);

            service.Layouts.Apply(NamedLayoutKind.Camera);
            Assert.Equal(0.05f, service.Vertical.CropLeft, 3);
            Assert.True(service.Vertical.Enabled);

            service.PrivacyOff();
            Assert.True(service.Preview.IsPrivacyCoverVisible);
            Assert.True(service.VerticalPreview.IsPrivacyCoverVisible);
            service.Layouts.Apply(NamedLayoutKind.Screen);
            Assert.True(service.Preview.IsPrivacyCoverVisible);
            Assert.True(service.VerticalPreview.IsPrivacyCoverVisible);

            await service.StopAsync();
            Assert.Equal(StreamStatus.Stopped, service.Status);
        }
        finally
        {
            await DisposeQuietly(service, session, video, clients, dir);
        }
    }

    [Fact]
    public void NewStreamService_StartsOnScreenLayout_UntilSavedSourcesLoad()
    {
        var path = Path.Combine(Path.GetTempPath(), $"pc-layouts-{Guid.NewGuid():N}.json");
        try
        {
            var first = new StreamService();
            using (var store = new SavedLayouts(first, new CameraLayoutController(first), path))
            {
                store.Load();
                first.Layouts.Apply(NamedLayoutKind.Camera);
                first.Layers.AddFromSource(SourceKind.Text);
            }

            Assert.Equal(NamedLayoutKind.Camera, first.Layouts.Current);
            Assert.NotEmpty(first.Layers.Layers);

            var second = new StreamService();
            Assert.Equal(NamedLayoutKind.Screen, second.Layouts.Current);
            Assert.Empty(second.Layers.Layers);
            Assert.Contains("Screen", second.Layouts.HonestyNote, StringComparison.OrdinalIgnoreCase);

            using var restored = new SavedLayouts(second, new CameraLayoutController(second), path);
            restored.Load();
            Assert.Equal(NamedLayoutKind.Camera, second.Layouts.Current);
            Assert.Equal(first.Layers.Layers.Select(l => l.Kind), second.Layers.Layers.Select(l => l.Kind));
        }
        finally
        {
            File.Delete(path);
        }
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

    private static StreamService CreateService(string stub, List<Stream> clients)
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

    private static async Task DisposeQuietly(
        StreamService? service,
        CaptureSession? session,
        FakeVideoCaptureSource? video,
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

        foreach (var client in clients)
        {
            PipeTestIo.Close(client);
        }

        try { Directory.Delete(dir, recursive: true); } catch { /* ignore */ }
    }
}
