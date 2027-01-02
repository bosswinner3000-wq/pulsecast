using Xunit;
using System.Diagnostics;
using PulseCast.App.Models;
using PulseCast.App.Services;

namespace PulseCast.App.Tests;

public class StreamServiceLifecycleTests
{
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
            // Emit one FFmpeg-style progress block, then wait for stdin 'q' (or timeout).
            const string script =
                "$ProgressPreference='SilentlyContinue'; " +
                "Write-Output 'frame=42'; Write-Output 'fps=30.0'; " +
                "Write-Output 'out_time_us=1000000'; Write-Output 'bitrate=1000.0kbits/s'; " +
                "Write-Output 'speed=1.0x'; Write-Output 'progress=continue'; " +
                "[Console]::Out.Flush(); " +
                "$null = [Console]::In.Read();";

            var progressSeen = new TaskCompletionSource<FfmpegProgressSnapshot>(
                TaskCreationOptions.RunContinuationsAsynchronously);

            await using var service = new StreamService(_ =>
            {
                var process = new Process
                {
                    StartInfo = new ProcessStartInfo
                    {
                        FileName = "powershell.exe",
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardInput = true,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true
                    },
                    EnableRaisingEvents = true
                };
                process.StartInfo.ArgumentList.Add("-NoProfile");
                process.StartInfo.ArgumentList.Add("-Command");
                process.StartInfo.ArgumentList.Add(script);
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
            await using var service = new StreamService(_ =>
            {
                var process = new Process
                {
                    StartInfo = new ProcessStartInfo
                    {
                        FileName = "powershell.exe",
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardInput = true,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true
                    },
                    EnableRaisingEvents = true
                };
                process.StartInfo.ArgumentList.Add("-NoProfile");
                process.StartInfo.ArgumentList.Add("-Command");
                process.StartInfo.ArgumentList.Add("Start-Sleep -Seconds 120");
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
            const string script =
                "$ProgressPreference='SilentlyContinue'; " +
                "[Console]::Error.WriteLine('fail unit-test-key in stderr'); " +
                "[Console]::Error.Flush(); " +
                "$null = [Console]::In.Read();";

            await using var service = new StreamService(_ =>
            {
                var process = new Process
                {
                    StartInfo = new ProcessStartInfo
                    {
                        FileName = "powershell.exe",
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardInput = true,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true
                    },
                    EnableRaisingEvents = true
                };
                process.StartInfo.ArgumentList.Add("-NoProfile");
                process.StartInfo.ArgumentList.Add("-Command");
                process.StartInfo.ArgumentList.Add(script);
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
            const string script =
                "$ProgressPreference='SilentlyContinue'; " +
                "[Console]::Error.WriteLine('fail unit-test-key in stderr'); " +
                "[Console]::Error.Flush(); " +
                "$null = [Console]::In.Read();";

            await using var service = new StreamService(_ =>
            {
                var process = new Process
                {
                    StartInfo = new ProcessStartInfo
                    {
                        FileName = "powershell.exe",
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardInput = true,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true
                    },
                    EnableRaisingEvents = true
                };
                process.StartInfo.ArgumentList.Add("-NoProfile");
                process.StartInfo.ArgumentList.Add("-Command");
                process.StartInfo.ArgumentList.Add(script);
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
            await using var service = new StreamService(_ =>
            {
                var process = new Process
                {
                    StartInfo = new ProcessStartInfo
                    {
                        FileName = "powershell.exe",
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardInput = true,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true
                    },
                    EnableRaisingEvents = true
                };
                process.StartInfo.ArgumentList.Add("-NoProfile");
                process.StartInfo.ArgumentList.Add("-Command");
                process.StartInfo.ArgumentList.Add("exit -10053");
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
            await failed.Task.WaitAsync(TimeSpan.FromSeconds(10));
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
            await using var service = new StreamService(_ =>
            {
                var n = Interlocked.Increment(ref launch);
                if (n == 1)
                {
                    var dying = new Process
                    {
                        StartInfo = new ProcessStartInfo
                        {
                            FileName = "powershell.exe",
                            UseShellExecute = false,
                            CreateNoWindow = true,
                            RedirectStandardInput = true,
                            RedirectStandardOutput = true,
                            RedirectStandardError = true
                        },
                        EnableRaisingEvents = true
                    };
                    dying.StartInfo.ArgumentList.Add("-NoProfile");
                    dying.StartInfo.ArgumentList.Add("-Command");
                    dying.StartInfo.ArgumentList.Add("exit -10053");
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
            await reconnectingSeen.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await secondStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await runningAfterRetry.Task.WaitAsync(TimeSpan.FromSeconds(10));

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
            await using var service = new StreamService(_ =>
            {
                Interlocked.Increment(ref launch);
                var dying = new Process
                {
                    StartInfo = new ProcessStartInfo
                    {
                        FileName = "powershell.exe",
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardInput = true,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true
                    },
                    EnableRaisingEvents = true
                };
                dying.StartInfo.ArgumentList.Add("-NoProfile");
                dying.StartInfo.ArgumentList.Add("-Command");
                dying.StartInfo.ArgumentList.Add("exit -10053");
                return dying;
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
            await failed.Task.WaitAsync(TimeSpan.FromSeconds(15));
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
            await using var service = new StreamService(_ =>
            {
                var n = Interlocked.Increment(ref launch);
                if (n == 1)
                {
                    var dying = new Process
                    {
                        StartInfo = new ProcessStartInfo
                        {
                            FileName = "powershell.exe",
                            UseShellExecute = false,
                            CreateNoWindow = true,
                            RedirectStandardInput = true,
                            RedirectStandardOutput = true,
                            RedirectStandardError = true
                        },
                        EnableRaisingEvents = true
                    };
                    dying.StartInfo.ArgumentList.Add("-NoProfile");
                    dying.StartInfo.ArgumentList.Add("-Command");
                    dying.StartInfo.ArgumentList.Add("exit -10053");
                    return dying;
                }

                // Slow second launch so Stop can race Reconnecting.
                var slow = new Process
                {
                    StartInfo = new ProcessStartInfo
                    {
                        FileName = "powershell.exe",
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardInput = true,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true
                    },
                    EnableRaisingEvents = true
                };
                slow.StartInfo.ArgumentList.Add("-NoProfile");
                slow.StartInfo.ArgumentList.Add("-Command");
                slow.StartInfo.ArgumentList.Add("Start-Sleep -Seconds 30");
                return slow;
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
            await reconnecting.Task.WaitAsync(TimeSpan.FromSeconds(10));

            var sw = Stopwatch.StartNew();
            // Same bound as the wait: a finished stop is not a hang. windows-latest has
            // taken ~7s to tree-kill the republish powershell, which is under this limit.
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
