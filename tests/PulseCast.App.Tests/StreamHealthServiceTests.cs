using System.Diagnostics;
using PulseCast.App.Models;
using PulseCast.App.Services;
using Xunit;

namespace PulseCast.App.Tests;

public class StreamHealthServiceTests
{
    [Fact]
    public void ResetHealthAfterReconnect_ClearsStreakAndNotifies()
    {
        var service = new StreamService();
        var updates = new List<StreamHealthWarning?>();
        service.HealthChanged += updates.Add;

        Assert.False(service.HealthMonitor.Observe(Snap(10, "0.40x", 0)).Changed);
        Assert.False(service.HealthMonitor.Observe(Snap(10, "0.40x", 0)).Changed);

        service.ResetHealthAfterReconnect();

        var next = service.HealthMonitor.Observe(Snap(10, "0.40x", 80));
        Assert.False(next.Changed);
        Assert.Null(next.Warning);
        Assert.Null(service.LastHealthWarning);
        Assert.Equal(new StreamHealthWarning?[] { null }, updates);
        Assert.DoesNotContain(service.HealthMonitor.Events, e => e.Kind == StreamHealthKind.DroppedFrames);
    }

    [Fact(Timeout = 25000)]
    public async Task ProgressDrain_RaisesOverloadOnce_ThenClears_WhenDropFramesStayZero()
    {
        var stub = CreateStubFfmpeg(out var dir);
        StreamService? service = null;
        try
        {
            var updates = new List<StreamHealthWarning?>();
            var gate = new object();
            var overloaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var cleared = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            service = new StreamService(info =>
            {
                info.FileName = OperatingSystem.IsWindows() ? "powershell.exe" : "/bin/sh";
                info.ArgumentList.Clear();
                if (OperatingSystem.IsWindows())
                {
                    info.ArgumentList.Add("-NoProfile");
                    info.ArgumentList.Add("-Command");
                    info.ArgumentList.Add(
                        "$ProgressPreference='SilentlyContinue'; " +
                        "function Emit($fps,$speed){ " +
                        "Write-Output ('fps=' + $fps); Write-Output ('speed=' + $speed); " +
                        "Write-Output 'drop_frames=0'; Write-Output 'progress=continue'; " +
                        "[Console]::Out.Flush() }; " +
                        "1..16 | ForEach-Object { Emit '10.0' '0.40x' }; " +
                        "1..6 | ForEach-Object { Emit '30.0' '1.00x' }; " +
                        "Start-Sleep -Seconds 30");
                }
                else
                {
                    info.ArgumentList.Add("-c");
                    info.ArgumentList.Add(
                        "i=0; while [ \"$i\" -lt 16 ]; do printf 'fps=10.0\\nspeed=0.40x\\ndrop_frames=0\\nprogress=continue\\n'; i=$((i+1)); done; " +
                        "i=0; while [ \"$i\" -lt 6 ]; do printf 'fps=30.0\\nspeed=1.00x\\ndrop_frames=0\\nprogress=continue\\n'; i=$((i+1)); done; " +
                        "exec sleep 30");
                }

                return new Process { StartInfo = info, EnableRaisingEvents = true };
            })
            {
                FfmpegPath = stub,
                GracefulQuitDeadline = TimeSpan.FromMilliseconds(200),
                ForcedExitDeadline = TimeSpan.FromSeconds(3),
                DrainDeadline = TimeSpan.FromMilliseconds(400)
            };

            service.HealthChanged += warning =>
            {
                lock (gate)
                {
                    updates.Add(warning);
                    if (warning?.Kind == StreamHealthKind.EncoderOverload)
                    {
                        overloaded.TrySetResult();
                    }
                    else if (warning is null && overloaded.Task.IsCompleted)
                    {
                        cleared.TrySetResult();
                    }
                }
            };

            await service.StartAsync(ValidConfig());
            using var healthWait = new CancellationTokenSource(TimeSpan.FromSeconds(18));
            await overloaded.Task.WaitAsync(healthWait.Token);
            await cleared.Task.WaitAsync(healthWait.Token);

            List<StreamHealthWarning?> seen;
            lock (gate)
            {
                seen = updates.ToList();
            }

            Assert.Equal(2, seen.Count);
            Assert.Equal(StreamHealthKind.EncoderOverload, seen[0]!.Kind);
            Assert.Null(seen[1]);
            Assert.Null(service.LastHealthWarning);

            await service.StopAsync();
        }
        finally
        {
            if (service is not null)
            {
                try { await service.DisposeAsync(); } catch { /* ignore */ }
            }

            DeleteQuietly(dir);
        }
    }

    [Fact(Timeout = 20000)]
    public async Task RepublishAfterDisconnect_ResetsTransientHealth()
    {
        var stub = CreateStubFfmpeg(out var dir);
        var launch = 0;
        StreamService? service = null;
        try
        {
            var updates = new List<StreamHealthWarning?>();
            var gate = new object();
            var progressCount = 0;
            var fourthProgress = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            service = new StreamService(info =>
            {
                var n = Interlocked.Increment(ref launch);
                info.FileName = OperatingSystem.IsWindows() ? "powershell.exe" : "/bin/sh";
                info.ArgumentList.Clear();
                if (OperatingSystem.IsWindows())
                {
                    info.ArgumentList.Add("-NoProfile");
                    info.ArgumentList.Add("-Command");
                    info.ArgumentList.Add(n == 1
                        ? "$ProgressPreference='SilentlyContinue'; " +
                          "1..13 | ForEach-Object { " +
                          "Write-Output 'fps=10.0'; Write-Output 'speed=0.40x'; " +
                          "Write-Output 'drop_frames=10'; Write-Output 'progress=continue' }; " +
                          "[Console]::Out.Flush(); exit 7"
                        : "$ProgressPreference='SilentlyContinue'; " +
                          "Write-Output 'fps=30.0'; Write-Output 'speed=1.00x'; " +
                          "Write-Output 'drop_frames=40'; Write-Output 'progress=continue'; " +
                          "[Console]::Out.Flush(); Start-Sleep -Seconds 30");
                }
                else
                {
                    info.ArgumentList.Add("-c");
                    info.ArgumentList.Add(n == 1
                        ? "i=0; while [ \"$i\" -lt 13 ]; do printf 'fps=10.0\\nspeed=0.40x\\ndrop_frames=10\\nprogress=continue\\n'; i=$((i+1)); done; exit 7"
                        : "printf 'fps=30.0\\nspeed=1.00x\\ndrop_frames=40\\nprogress=continue\\n'; exec sleep 30");
                }

                return new Process { StartInfo = info, EnableRaisingEvents = true };
            })
            {
                FfmpegPath = stub,
                AutoRepublishOnRtmpDisconnect = true,
                // Exit 7 stands in for a Winsock disconnect so this path runs on Linux.
                // Production republish still requires -10053/-10054/-10061.
                TransientDisconnectOverride = code => code == 7,
                RepublishBackoff = TimeSpan.Zero,
                GracefulQuitDeadline = TimeSpan.FromMilliseconds(200),
                ForcedExitDeadline = TimeSpan.FromSeconds(3),
                DrainDeadline = TimeSpan.FromMilliseconds(400)
            };

            service.HealthChanged += warning =>
            {
                lock (gate)
                {
                    updates.Add(warning);
                }
            };
            service.ProgressChanged += _ =>
            {
                if (Interlocked.Increment(ref progressCount) >= 14)
                {
                    fourthProgress.TrySetResult();
                }
            };

            var runningAgain = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var sawRunning = 0;
            service.StatusChanged += status =>
            {
                if (status == StreamStatus.Running && Interlocked.Increment(ref sawRunning) >= 2)
                {
                    runningAgain.TrySetResult();
                }
            };

            var start = service.StartAsync(ValidConfig());
            await runningAgain.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await fourthProgress.Task.WaitAsync(TimeSpan.FromSeconds(8));
            await Task.Delay(100);

            Assert.Equal(2, launch);
            Assert.Null(service.HealthMonitor.ActiveWarning);
            Assert.Contains(service.HealthMonitor.Events, e => e.Kind == StreamHealthKind.EncoderOverload);
            lock (gate)
            {
                Assert.DoesNotContain(updates, w => w?.Kind == StreamHealthKind.DroppedFrames);
                Assert.Contains(updates, w => w?.Kind == StreamHealthKind.EncoderOverload);
                Assert.Contains(updates, w => w is null);
            }

            await service.StopAsync();
            await start;
        }
        finally
        {
            if (service is not null)
            {
                try { await service.DisposeAsync(); } catch { /* ignore */ }
            }

            DeleteQuietly(dir);
        }
    }

    private static FfmpegProgressSnapshot Snap(double fps, string speed, long dropFrames)
    {
        var raw = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["progress"] = "continue",
            ["fps"] = fps.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture),
            ["speed"] = speed,
            ["drop_frames"] = dropFrames.ToString()
        };
        return FfmpegProgressSnapshot.FromDictionary(raw);
    }

    private static StreamConfig ValidConfig() => new()
    {
        ServerUrl = "rtmp://localhost/live",
        StreamKey = "unit-test-key",
        Encoder = "Windows",
        ResolvedFfmpegEncoder = "h264_mf",
        BitrateKbps = 6000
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
}
