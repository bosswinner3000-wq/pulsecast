using System.Diagnostics;
using System.IO.Pipes;
using PulseCast.App.Capture;
using PulseCast.App.Models;
using PulseCast.App.Services;
using Xunit;

namespace PulseCast.App.Tests;

public class StreamServiceHardwareFallbackTests
{
    [Fact(Timeout = 20000)]
    public async Task StartAsync_HardwareFallback_RecreatesCaptureBridgeWithoutDeadlockingGate()
    {
        var stubDir = Path.Combine(Path.GetTempPath(), "pulsecast-ffmpeg-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stubDir);
        var stub = Path.Combine(stubDir, "ffmpeg.exe");
        File.WriteAllText(stub, "stub");

        var calls = 0;
        string? firstVideoPipe = null;
        string? secondVideoPipe = null;
        string[]? secondArgs = null;
        var clients = new List<NamedPipeClientStream>();
        StreamService? service = null;

        try
        {
            var config = new StreamConfig
            {
                ServerUrl = "rtmp://localhost/live",
                StreamKey = "unit-test-key",
                Encoder = EncoderLabels.Nvenc,
                ResolvedFfmpegEncoder = "h264_nvenc",
                BitrateKbps = 2500,
                InputKind = CaptureInputKind.WindowsCapture,
                CaptureWidth = 320,
                CaptureHeight = 180,
                CaptureFrameRate = 30
            };

            service = new StreamService(info =>
            {
                var n = Interlocked.Increment(ref calls);
                if (n == 1)
                {
                    firstVideoPipe = config.CaptureVideoPipePath;
                    throw new InvalidOperationException("hw encoder init failed");
                }

                secondVideoPipe = config.CaptureVideoPipePath;
                secondArgs = info.ArgumentList.ToArray();
                // Pipes are already accepting. Connect before the second process
                // starts so CompleteConnect does not sit on the 15 s pipe timeout.
                clients.Add(ConnectPipe(config.CaptureVideoPipePath));
                clients.Add(ConnectPipe(config.CaptureAudioPipePath));
                return CreateIdleProcess();
            })
            {
                FfmpegPath = stub,
                AllowEncoderFallback = true,
                GracefulQuitDeadline = TimeSpan.FromMilliseconds(200),
                ForcedExitDeadline = TimeSpan.FromSeconds(2),
                DrainDeadline = TimeSpan.FromMilliseconds(200)
            };

            await using var session = new CaptureSession(video: null, microphone: null, loopback: null);
            var start = service.StartAsync(config, captureSession: session, ownsCaptureSession: false);
            var startDone = await Task.WhenAny(start, Task.Delay(TimeSpan.FromSeconds(8)));
            Assert.True(
                ReferenceEquals(startDone, start),
                "StartAsync did not finish; hardware fallback likely deadlocked on _gate while status is " + service.Status);
            await start;

            Assert.Equal(StreamStatus.Running, service.Status);
            Assert.Equal(2, calls);
            Assert.False(string.IsNullOrWhiteSpace(firstVideoPipe));
            Assert.False(string.IsNullOrWhiteSpace(secondVideoPipe));
            Assert.NotEqual(firstVideoPipe, secondVideoPipe);
            Assert.NotNull(service.LastEncoderSelection);
            Assert.True(service.LastEncoderSelection!.FellBack);
            Assert.Equal("libx264", service.LastEncoderSelection.FfmpegId);
            var relaunch = string.Join(" ", secondArgs ?? Array.Empty<string>());
            Assert.Contains("libx264", relaunch, StringComparison.Ordinal);
            Assert.DoesNotContain("h264_nvenc", relaunch, StringComparison.Ordinal);

            var stop = service.StopAsync();
            var stopDone = await Task.WhenAny(stop, Task.Delay(TimeSpan.FromSeconds(5)));
            Assert.True(
                ReferenceEquals(stopDone, stop),
                "StopAsync did not finish; _gate still held after hardware fallback.");
            await stop;
            Assert.Equal(StreamStatus.Stopped, service.Status);
        }
        finally
        {
            if (service is not null && service.Status != StreamStatus.Starting)
            {
                try
                {
                    var dispose = service.DisposeAsync().AsTask();
                    await Task.WhenAny(dispose, Task.Delay(TimeSpan.FromSeconds(5)));
                }
                catch
                {
                    // Teardown is best-effort; the assertions above are the gate.
                }
            }

            foreach (var client in clients)
            {
                try { await client.DisposeAsync(); } catch { /* ignore */ }
            }

            try { Directory.Delete(stubDir, recursive: true); } catch { /* ignore */ }
        }
    }

    private static NamedPipeClientStream ConnectPipe(string? pipePath)
    {
        if (string.IsNullOrWhiteSpace(pipePath))
        {
            throw new InvalidOperationException("Capture pipe path was not published before relaunch.");
        }

        var leaf = pipePath;
        const string prefix = @"\\.\pipe\";
        if (leaf.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            leaf = leaf[prefix.Length..];
        }

        var client = new NamedPipeClientStream(".", leaf, PipeDirection.In, PipeOptions.Asynchronous);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        client.ConnectAsync(cts.Token).GetAwaiter().GetResult();
        return client;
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
}
