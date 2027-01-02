using Xunit;
using System.Diagnostics;
using PulseCast.App.Models;
using PulseCast.App.Services;
using PulseCast.App.Tests.Fakes;

namespace PulseCast.App.Tests;

// Runs after the parallel tests, whose load can hold a stub process past its wait on CI.
[Collection(VerticalRecordingCollection.Name)]
public class StreamServiceLifecycleTests
{
    private const string QuitOnKey = "pause > nul";
    private const string StderrThenWait = "echo fail unit-test-key in stderr 1>&2 & " + QuitOnKey;

    private static StreamConfig ValidConfig() => new()
    {
        ServerUrl = "rtmp://localhost/live",
        StreamKey = "unit-test-key",
        Encoder = "Windows",
        // Stub ffmpeg.exe cannot answer -encoders; skip capability probe in lifecycle tests.
        ResolvedFfmpegEncoder = "h264_mf",
        BitrateKbps = 2500
    };

    private static string CreateStubFfmpeg(out string directory)
    {
        directory = Path.Combine(Path.GetTempPath(), "pulsecast-ffmpeg-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "ffmpeg.exe");
        File.WriteAllText(path, "stub");
        return path;
    }

    private static void DeleteQuietly(string? directory)
    {
        if (directory is null)
        {
            return;
        }

        try { Directory.Delete(directory, recursive: true); } catch { /* ignore */ }
    }

    [Fact]
    public async Task StartAsync_RejectsDoubleStart()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stub = CreateStubFfmpeg(out var dir);
        try
        {
            var service = new StreamService(_ =>
            {
                var process = new Process
                {
                    StartInfo = new ProcessStartInfo
                    {
                        FileName = "cmd.exe",
                        Arguments = "/c ping 127.0.0.1 -n 30 > nul",
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardInput = true
                    },
                    EnableRaisingEvents = true
                };
                started.TrySetResult();
                return process;
            })
            {
                FfmpegPath = stub,
                GracefulQuitDeadline = TimeSpan.FromMilliseconds(200),
                ForcedExitDeadline = TimeSpan.FromSeconds(2),
                DrainDeadline = TimeSpan.FromMilliseconds(200)
            };

            var first = service.StartAsync(ValidConfig());
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await service.StartAsync(ValidConfig());
            Assert.Equal("Stream is already starting or running.", service.LastFailure);

            await service.StopAsync();
            await first;
            await service.DisposeAsync();
        }
        finally
        {
            DeleteQuietly(dir);
        }
    }

    [Fact]
    public async Task StopAsync_IsIdempotent_WhenNeverStarted()
    {
        await using var service = new StreamService();
        await service.StopAsync();
        await service.StopAsync();
        Assert.Equal(StreamStatus.Stopped, service.Status);
    }

    [Fact]
    public async Task StartAsync_FailsClosed_WhenProcessCannotStart()
    {
        var stub = CreateStubFfmpeg(out var dir);
        try
        {
            await using var service = new StreamService(_ => throw new InvalidOperationException("boom unit-test-key"))
            {
                FfmpegPath = stub
            };
            await service.StartAsync(ValidConfig());
            Assert.Equal(StreamStatus.Failed, service.Status);
            Assert.DoesNotContain("unit-test-key", service.LastFailure ?? string.Empty, StringComparison.Ordinal);
            Assert.Contains(DiagnosticRedactor.Mask, service.LastFailure ?? string.Empty, StringComparison.Ordinal);
        }
        finally
        {
            DeleteQuietly(dir);
        }
    }

    [Fact]
    public async Task StartAsync_FailsClosed_WhenFfmpegMissing()
    {
        await using var service = new StreamService(_ => throw new InvalidOperationException("should not launch"));
        service.FfmpegPath = Path.Combine(
            Path.GetTempPath(),
            "pulsecast-missing-" + Guid.NewGuid().ToString("N"),
            "ffmpeg.exe");

        await service.StartAsync(ValidConfig());
        Assert.Equal(StreamStatus.Failed, service.Status);
        Assert.Contains("FFmpeg was not found", service.LastFailure ?? string.Empty, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StartAsync_FailsClosed_WhenStartThrowsOnCreatedProcess()
    {
        var stub = CreateStubFfmpeg(out var dir);
        try
        {
            // Discovery succeeds (stub path), but Start() fails because the factory rewrites FileName.
            await using var service = new StreamService(info =>
            {
                info.FileName = Path.Combine(
                    Path.GetTempPath(),
                    "pulsecast-missing-" + Guid.NewGuid().ToString("N"),
                    "ffmpeg.exe");
                return new Process { StartInfo = info, EnableRaisingEvents = true };
            })
            {
                FfmpegPath = stub
            };

            await service.StartAsync(ValidConfig());
            Assert.Equal(StreamStatus.Failed, service.Status);
            Assert.False(string.IsNullOrWhiteSpace(service.LastFailure));
            Assert.DoesNotContain("unit-test-key", service.LastFailure ?? string.Empty, StringComparison.Ordinal);
        }
        finally
        {
            DeleteQuietly(dir);
        }
    }

    [Fact]
    public async Task StartAsync_DoesNotOverwriteRunning_WhenConfigInvalid()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stub = CreateStubFfmpeg(out var dir);
        try
        {
            var service = new StreamService(_ =>
            {
                var process = new Process
                {
                    StartInfo = new ProcessStartInfo
                    {
                        FileName = "cmd.exe",
                        Arguments = "/c ping 127.0.0.1 -n 30 > nul",
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardInput = true
                    },
                    EnableRaisingEvents = true
                };
                started.TrySetResult();
                return process;
            })
            {
                FfmpegPath = stub,
                GracefulQuitDeadline = TimeSpan.FromMilliseconds(200),
                ForcedExitDeadline = TimeSpan.FromSeconds(2),
                DrainDeadline = TimeSpan.FromMilliseconds(200)
            };

            var first = service.StartAsync(ValidConfig());
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(StreamStatus.Running, service.Status);

            var bad = ValidConfig();
            bad.ServerUrl = "http://not-rtmp";
            await service.StartAsync(bad);

            Assert.Equal(StreamStatus.Running, service.Status);
            Assert.Equal("Stream is already starting or running.", service.LastFailure);

            await service.StopAsync();
            await first;
            await service.DisposeAsync();
        }
        finally
        {
            DeleteQuietly(dir);
        }
    }

    [Fact]
    public async Task StartAsync_ParsesProgress_FromFakeChildStdout()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stub = CreateStubFfmpeg(out var dir);
        try
        {
            // Emit one FFmpeg-style progress block, then wait for stdin 'q'.
            const string script =
                "echo frame=42&echo fps=30.0&echo out_time_us=1000000&echo bitrate=1000.0kbits/s&" +
                "echo speed=1.0x&echo progress=continue&" + QuitOnKey;

            var progressSeen = new TaskCompletionSource<FfmpegProgressSnapshot>(
                TaskCreationOptions.RunContinuationsAsynchronously);

            await using var service = new StreamService(info =>
            {
                var process = MockHardwareHarness.CreateCommandProcess(info, script);
                started.TrySetResult();
                return process;
            })
            {
                FfmpegPath = stub,
                GracefulQuitDeadline = TimeSpan.FromSeconds(2),
                ForcedExitDeadline = TimeSpan.FromSeconds(2),
                DrainDeadline = TimeSpan.FromSeconds(1)
            };

            service.ProgressChanged += snapshot => progressSeen.TrySetResult(snapshot);

            var start = service.StartAsync(ValidConfig());
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));

            var snapshot = await progressSeen.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(42, snapshot.Frame);
            Assert.Equal(StreamStatus.Running, service.Status);

            await service.StopAsync();
            await start;
            Assert.Equal(StreamStatus.Stopped, service.Status);
        }
        finally
        {
            DeleteQuietly(dir);
        }
    }

    [Fact]
    public async Task StopAsync_ForceKills_WhenGracefulQuitIgnored()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stub = CreateStubFfmpeg(out var dir);
        try
        {
            // Child ignores stdin and must be tree-killed after the graceful deadline.
            await using var service = new StreamService(info =>
            {
                var process = MockHardwareHarness.CreateCommandProcess(info, "ping 127.0.0.1 -n 120 > nul");
                started.TrySetResult();
                return process;
            })
            {
                FfmpegPath = stub,
                GracefulQuitDeadline = TimeSpan.FromMilliseconds(400),
                ForcedExitDeadline = TimeSpan.FromSeconds(3),
                DrainDeadline = TimeSpan.FromMilliseconds(400)
            };

            var start = service.StartAsync(ValidConfig());
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(StreamStatus.Running, service.Status);

            var sw = Stopwatch.StartNew();
            await service.StopAsync();
            sw.Stop();

            await start;
            Assert.Equal(StreamStatus.Stopped, service.Status);
            Assert.True(sw.Elapsed >= TimeSpan.FromMilliseconds(300), $"Expected graceful wait, took {sw.Elapsed}");
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(8), $"Stop took {sw.Elapsed}");
        }
        finally
        {
            DeleteQuietly(dir);
        }
    }

    [Fact]
    public async Task StopAsync_RedactsStreamKey_FromCapturedStderr()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stub = CreateStubFfmpeg(out var dir);
        try
        {
            await using var service = new StreamService(info =>
            {
                var process = MockHardwareHarness.CreateCommandProcess(info, StderrThenWait);
                started.TrySetResult();
                return process;
            })
            {
                FfmpegPath = stub,
                GracefulQuitDeadline = TimeSpan.FromSeconds(2),
                ForcedExitDeadline = TimeSpan.FromSeconds(2),
                DrainDeadline = TimeSpan.FromSeconds(1)
            };

            var start = service.StartAsync(ValidConfig());
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await Task.Delay(500); // allow stderr drain to capture
            await service.StopAsync();
            await start;

            Assert.DoesNotContain("unit-test-key", service.LastStderrRedacted, StringComparison.Ordinal);
            Assert.Contains(DiagnosticRedactor.Mask, service.LastStderrRedacted, StringComparison.Ordinal);
        }
        finally
        {
            DeleteQuietly(dir);
        }
    }

    [Fact]
    public async Task StopAsync_SecondCall_DoesNotUnmaskPreviouslyRedactedStderr()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stub = CreateStubFfmpeg(out var dir);
        try
        {
            await using var service = new StreamService(info =>
            {
                var process = MockHardwareHarness.CreateCommandProcess(info, StderrThenWait);
                started.TrySetResult();
                return process;
            })
            {
                FfmpegPath = stub,
                GracefulQuitDeadline = TimeSpan.FromSeconds(2),
                ForcedExitDeadline = TimeSpan.FromSeconds(2),
                DrainDeadline = TimeSpan.FromSeconds(1)
            };

            var start = service.StartAsync(ValidConfig());
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await Task.Delay(500);
            await service.StopAsync();
            await start;

            var afterFirst = service.LastStderrRedacted;
            Assert.DoesNotContain("unit-test-key", afterFirst, StringComparison.Ordinal);

            await service.StopAsync();
            Assert.Equal(afterFirst, service.LastStderrRedacted);
            Assert.DoesNotContain("unit-test-key", service.LastStderrRedacted, StringComparison.Ordinal);
        }
        finally
        {
            DeleteQuietly(dir);
        }
    }

    [Fact]
    public async Task DisposeAsync_StopsRunningSession()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stub = CreateStubFfmpeg(out var dir);
        try
        {
            var service = new StreamService(_ =>
            {
                var process = new Process
                {
                    StartInfo = new ProcessStartInfo
                    {
                        FileName = "cmd.exe",
                        Arguments = "/c ping 127.0.0.1 -n 60 > nul",
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardInput = true,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true
                    },
                    EnableRaisingEvents = true
                };
                started.TrySetResult();
                return process;
            })
            {
                FfmpegPath = stub,
                GracefulQuitDeadline = TimeSpan.FromMilliseconds(200),
                ForcedExitDeadline = TimeSpan.FromSeconds(2),
                DrainDeadline = TimeSpan.FromMilliseconds(200)
            };

            var start = service.StartAsync(ValidConfig());
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(StreamStatus.Running, service.Status);

            await service.DisposeAsync();
            await start;
            Assert.Equal(StreamStatus.Stopped, service.Status);
        }
        finally
        {
            DeleteQuietly(dir);
        }
    }

    [Fact]
    public async Task UnexpectedExit_MapsWsaeconnaborted_ToPlainSessionMessage()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var failed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stub = CreateStubFfmpeg(out var dir);
        try
        {
            await using var service = new StreamService(info =>
            {
                var process = MockHardwareHarness.CreateExitProcess(info, FfmpegExitMessage.Wsaeconnaborted);
                started.TrySetResult();
                return process;
            })
            {
                FfmpegPath = stub,
                // Disable automatic republish so this test asserts the Session message only.
                AutoRepublishOnRtmpDisconnect = false,
                GracefulQuitDeadline = TimeSpan.FromSeconds(1),
                ForcedExitDeadline = TimeSpan.FromSeconds(1),
                DrainDeadline = TimeSpan.FromMilliseconds(400)
            };

            service.StatusChanged += status =>
            {
                if (status == StreamStatus.Failed)
                {
                    failed.TrySetResult();
                }
            };

            var start = service.StartAsync(ValidConfig());
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await MockHardwareHarness.WaitOrDescribeAsync(
                failed.Task, TimeSpan.FromSeconds(10), "failure", service, start, () => 1);
            await start;

            Assert.Equal(StreamStatus.Failed, service.Status);
            Assert.Contains("RTMP", service.LastFailure ?? string.Empty, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("aborted", service.LastFailure ?? string.Empty, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("-10053", service.LastFailure ?? string.Empty, StringComparison.Ordinal);
        }
        finally
        {
            DeleteQuietly(dir);
        }
    }

    [Fact]
    public async Task UnexpectedRtmpDisconnect_RetriesOnce_ThenRuns()
    {
        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reconnectingSeen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runningAfterRetry = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stub = CreateStubFfmpeg(out var dir);
        var launch = 0;
        try
        {
            await using var service = new StreamService(info =>
            {
                var n = Interlocked.Increment(ref launch);
                if (n == 1)
                {
                    var dying = MockHardwareHarness.CreateExitProcess(info, FfmpegExitMessage.Wsaeconnaborted);
                    firstStarted.TrySetResult();
                    return dying;
                }

                var alive = new Process
                {
                    StartInfo = new ProcessStartInfo
                    {
                        FileName = "cmd.exe",
                        Arguments = "/c ping 127.0.0.1 -n 60 > nul",
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardInput = true,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true
                    },
                    EnableRaisingEvents = true
                };
                secondStarted.TrySetResult();
                return alive;
            })
            {
                FfmpegPath = stub,
                AutoRepublishOnRtmpDisconnect = true,
                RepublishBackoff = TimeSpan.Zero,
                GracefulQuitDeadline = TimeSpan.FromMilliseconds(200),
                ForcedExitDeadline = TimeSpan.FromSeconds(2),
                DrainDeadline = TimeSpan.FromMilliseconds(200)
            };

            var sawRunning = 0;
            service.StatusChanged += status =>
            {
                if (status == StreamStatus.Reconnecting)
                {
                    reconnectingSeen.TrySetResult();
                }

                if (status == StreamStatus.Running && Interlocked.Increment(ref sawRunning) >= 2)
                {
                    runningAfterRetry.TrySetResult();
                }
            };

            var start = service.StartAsync(ValidConfig());
            await firstStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await MockHardwareHarness.WaitOrDescribeAsync(
                reconnectingSeen.Task, TimeSpan.FromSeconds(10), "reconnect", service, start, () => Volatile.Read(ref launch));
            await MockHardwareHarness.WaitOrDescribeAsync(
                secondStarted.Task, TimeSpan.FromSeconds(10), "second launch", service, start, () => Volatile.Read(ref launch));
            await MockHardwareHarness.WaitOrDescribeAsync(
                runningAfterRetry.Task, TimeSpan.FromSeconds(10), "running status after retry", service, start, () => Volatile.Read(ref launch));

            Assert.Equal(StreamStatus.Running, service.Status);
            Assert.Equal(2, launch);

            await service.StopAsync();
            await start;
            Assert.Equal(StreamStatus.Stopped, service.Status);
        }
        finally
        {
            DeleteQuietly(dir);
        }
    }

    [Fact]
    public async Task SecondRtmpDisconnect_FailsWithPlainWords_NoSecondRetry()
    {
        var failed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stub = CreateStubFfmpeg(out var dir);
        var launch = 0;
        try
        {
            await using var service = new StreamService(info =>
            {
                Interlocked.Increment(ref launch);
                return MockHardwareHarness.CreateExitProcess(info, FfmpegExitMessage.Wsaeconnaborted);
            })
            {
                FfmpegPath = stub,
                AutoRepublishOnRtmpDisconnect = true,
                MaxRtmpRepublishAttempts = 1,
                RepublishBackoff = TimeSpan.Zero,
                GracefulQuitDeadline = TimeSpan.FromMilliseconds(200),
                ForcedExitDeadline = TimeSpan.FromSeconds(2),
                DrainDeadline = TimeSpan.FromMilliseconds(200)
            };

            service.StatusChanged += status =>
            {
                if (status == StreamStatus.Failed)
                {
                    failed.TrySetResult();
                }
            };

            var start = service.StartAsync(ValidConfig());
            await MockHardwareHarness.WaitOrDescribeAsync(
                failed.Task, TimeSpan.FromSeconds(15), "failure", service, start, () => Volatile.Read(ref launch));
            await start;

            Assert.Equal(StreamStatus.Failed, service.Status);
            Assert.Equal(2, launch); // initial + one retry only
            Assert.Contains("RTMP", service.LastFailure ?? string.Empty, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("-10053", service.LastFailure ?? string.Empty, StringComparison.Ordinal);
        }
        finally
        {
            DeleteQuietly(dir);
        }
    }

    [Fact]
    public async Task StopAsync_DuringReconnecting_DoesNotHang()
    {
        var reconnecting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stub = CreateStubFfmpeg(out var dir);
        var launch = 0;
        try
        {
            await using var service = new StreamService(info =>
            {
                var n = Interlocked.Increment(ref launch);
                if (n == 1)
                return MockHardwareHarness.CreateExitProcess(info, FfmpegExitMessage.Wsaeconnaborted);

                // Slow second launch so Stop can race Reconnecting.
                return MockHardwareHarness.CreateIdleProcess();
            })
            {
                FfmpegPath = stub,
                AutoRepublishOnRtmpDisconnect = true,
                RepublishBackoff = TimeSpan.Zero,
                GracefulQuitDeadline = TimeSpan.FromMilliseconds(300),
                ForcedExitDeadline = TimeSpan.FromSeconds(2),
                DrainDeadline = TimeSpan.FromMilliseconds(200)
            };

            service.StatusChanged += status =>
            {
                if (status == StreamStatus.Reconnecting)
                {
                    reconnecting.TrySetResult();
                }
            };

            var start = service.StartAsync(ValidConfig());
            await MockHardwareHarness.WaitOrDescribeAsync(
                reconnecting.Task, TimeSpan.FromSeconds(10), "reconnect", service, start, () => Volatile.Read(ref launch));

            var sw = Stopwatch.StartNew();
            // A finished stop is not a hang. windows-latest has taken ~7s to tree-kill a
            // republish stub, which is under this limit.
            var hangLimit = TimeSpan.FromSeconds(8);
            await service.StopAsync().WaitAsync(hangLimit);
            sw.Stop();

            await start.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(StreamStatus.Stopped, service.Status);
            Assert.True(sw.Elapsed < hangLimit, $"Stop hung during reconnect: {sw.Elapsed}");
        }
        finally
        {
            DeleteQuietly(dir);
        }
    }
}
