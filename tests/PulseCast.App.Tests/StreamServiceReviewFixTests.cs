using System.Diagnostics;
using PulseCast.App.Models;
using PulseCast.App.Services;
using Xunit;

namespace PulseCast.App.Tests;

public class StreamServiceReviewFixTests
{
    [Fact]
    public async Task StartAsync_CreatesRecordingDirectoryBeforeLaunch()
    {
        var root = Path.Combine(Path.GetTempPath(), "pulsecast-rec-" + Guid.NewGuid().ToString("N"));
        var recording = Path.Combine(root, "PulseCast", "recording.mp4");
        var stubDir = Path.Combine(Path.GetTempPath(), "pulsecast-ffmpeg-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stubDir);
        var stub = Path.Combine(stubDir, "ffmpeg.exe");
        File.WriteAllText(stub, "stub");

        var directoryExistedAtLaunch = false;
        string[]? launchArgs = null;
        StreamService? service = null;
        try
        {
            Assert.False(Directory.Exists(Path.GetDirectoryName(recording)));
            service = new StreamService(info =>
            {
                directoryExistedAtLaunch = Directory.Exists(Path.GetDirectoryName(recording));
                launchArgs = info.ArgumentList.ToArray();
                return CreateIdleProcess();
            })
            {
                FfmpegPath = stub,
                GracefulQuitDeadline = TimeSpan.FromMilliseconds(200),
                ForcedExitDeadline = TimeSpan.FromSeconds(2),
                DrainDeadline = TimeSpan.FromMilliseconds(200)
            };

            var config = new StreamConfig
            {
                ServerUrl = "rtmp://localhost/live",
                StreamKey = "unit-test-key",
                Encoder = "Windows",
                ResolvedFfmpegEncoder = "h264_mf",
                BitrateKbps = 2500,
                RecordLocally = true,
                LocalRecordingPath = recording
            };

            await service.StartAsync(config);
            Assert.Equal(StreamStatus.Running, service.Status);
            Assert.True(directoryExistedAtLaunch);
            Assert.True(Directory.Exists(Path.GetDirectoryName(recording)));
            Assert.NotNull(launchArgs);
            Assert.Contains("-y", launchArgs);
            Assert.Contains("tee", launchArgs);

            await service.StopAsync();
        }
        finally
        {
            if (service is not null)
            {
                try { await service.DisposeAsync(); } catch { /* ignore */ }
            }

            try { Directory.Delete(root, recursive: true); } catch { /* ignore */ }
            try { Directory.Delete(stubDir, recursive: true); } catch { /* ignore */ }
        }
    }

    [Fact(Timeout = 20000)]
    public async Task StartAsync_EncoderProbe_DoesNotHoldGateSoStopCanFinish()
    {
        var stubDir = Path.Combine(Path.GetTempPath(), "pulsecast-ffmpeg-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stubDir);
        var stub = Path.Combine(stubDir, "ffmpeg.exe");
        File.WriteAllText(stub, "stub");

        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runner = new BlockingRunner(entered);
        StreamService? service = null;
        try
        {
            service = new StreamService(_ => throw new InvalidOperationException("probe should be canceled before launch"))
            {
                FfmpegPath = stub,
                EncoderProbe = new FfmpegProbe(runner, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(30)),
                GracefulQuitDeadline = TimeSpan.FromMilliseconds(200),
                ForcedExitDeadline = TimeSpan.FromSeconds(2),
                DrainDeadline = TimeSpan.FromMilliseconds(200)
            };

            var config = new StreamConfig
            {
                ServerUrl = "rtmp://localhost/live",
                StreamKey = "unit-test-key",
                Encoder = "Auto",
                BitrateKbps = 2500
            };

            var start = service.StartAsync(config);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(StreamStatus.Starting, service.Status);

            var stop = service.StopAsync();
            var stopDone = await Task.WhenAny(stop, Task.Delay(TimeSpan.FromSeconds(3)));
            Assert.True(
                ReferenceEquals(stopDone, stop),
                "StopAsync did not finish; encoder probe is still holding _gate. Status=" + service.Status);
            await stop;
            await start.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(StreamStatus.Stopped, service.Status);
        }
        finally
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
                    // Teardown is best-effort.
                }
            }

            try { Directory.Delete(stubDir, recursive: true); } catch { /* ignore */ }
        }
    }

    private sealed class BlockingRunner : IProcessOutputRunner
    {
        private readonly TaskCompletionSource _entered;

        public BlockingRunner(TaskCompletionSource entered) => _entered = entered;

        public async Task<ProcessOutputResult> RunAsync(
            string fileName,
            IReadOnlyList<string> arguments,
            TimeSpan timeout,
            CancellationToken cancellationToken = default)
        {
            _entered.TrySetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(false);
            return new ProcessOutputResult(0, string.Empty, string.Empty, TimedOut: false);
        }
    }

    private static Process CreateIdleProcess()
    {
        var startInfo = new ProcessStartInfo
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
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
