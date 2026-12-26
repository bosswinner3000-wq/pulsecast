using System.Diagnostics;
using PulseCast.App.Models;
using PulseCast.App.Services;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Milestone 5.2: independent also-send-to lane status / reconnect.</summary>
public class StreamServiceDualOutputTests
{
    [Fact]
    public async Task DualSynthetic_AlsoLaneFail_LeavesPrimaryRunning()
    {
        var stub = CreateStubFfmpeg(out var dir);
        var launch = 0;
        try
        {
            await using var service = new StreamService(_ =>
            {
                var n = Interlocked.Increment(ref launch);
                // Primary stays alive; also dies with a non-transient code.
                if (n == 1)
                {
                    return LongLivedProcess();
                }

                return ExitProcess(1);
            })
            {
                FfmpegPath = stub,
                AutoRepublishOnRtmpDisconnect = true,
                GracefulQuitDeadline = TimeSpan.FromMilliseconds(200),
                ForcedExitDeadline = TimeSpan.FromSeconds(2),
                DrainDeadline = TimeSpan.FromMilliseconds(200)
            };

            var alsoFailed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            service.Lanes.Changed += () =>
            {
                if (service.Lanes.Also?.Status == StreamStatus.Failed)
                {
                    alsoFailed.TrySetResult();
                }
            };

            var start = service.StartAsync(DualConfig());
            await alsoFailed.Task.WaitAsync(TimeSpan.FromSeconds(15));
            await Task.Delay(200);

            Assert.Equal(StreamStatus.Running, service.Lanes.Primary.Status);
            Assert.Equal(StreamStatus.Failed, service.Lanes.Also!.Status);
            Assert.Equal(StreamStatus.Running, service.Status);
            Assert.True(service.Lanes.AnyRunning);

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
    public async Task DualSynthetic_AlsoTransientDisconnect_ReconnectingDoesNotStopPrimary()
    {
        var stub = CreateStubFfmpeg(out var dir);
        var launch = 0;
        try
        {
            await using var service = new StreamService(_ =>
            {
                var n = Interlocked.Increment(ref launch);
                if (n == 1)
                {
                    return LongLivedProcess();
                }

                if (n == 2)
                {
                    return ExitProcess(FfmpegExitMessage.Wsaeconnaborted);
                }

                return LongLivedProcess();
            })
            {
                FfmpegPath = stub,
                AutoRepublishOnRtmpDisconnect = true,
                GracefulQuitDeadline = TimeSpan.FromMilliseconds(200),
                ForcedExitDeadline = TimeSpan.FromSeconds(2),
                DrainDeadline = TimeSpan.FromMilliseconds(200)
            };

            var alsoRunningAgain = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var sawAlsoReconnect = 0;
            service.Lanes.Changed += () =>
            {
                if (service.Lanes.Also?.Status == StreamStatus.Reconnecting)
                {
                    Interlocked.Exchange(ref sawAlsoReconnect, 1);
                }

                if (Interlocked.CompareExchange(ref sawAlsoReconnect, 1, 1) == 1
                    && service.Lanes.Also?.Status == StreamStatus.Running
                    && service.Lanes.Primary.Status == StreamStatus.Running)
                {
                    alsoRunningAgain.TrySetResult();
                }
            };

            var start = service.StartAsync(DualConfig());
            await alsoRunningAgain.Task.WaitAsync(TimeSpan.FromSeconds(20));

            Assert.Equal(StreamStatus.Running, service.Lanes.Primary.Status);
            Assert.Equal(StreamStatus.Running, service.Lanes.Also!.Status);
            Assert.True(launch >= 3);
            Assert.Equal(1, CountOccurrences(service.LaunchArgumentsRedacted, " | also: "));

            await service.StopAsync();
            await start;
        }
        finally
        {
            DeleteQuietly(dir);
        }
    }

    [Fact]
    public async Task DualSynthetic_AlsoStderr_IsCapturedRedacted_AndDoesNotLeakAlsoKey()
    {
        var stub = CreateStubFfmpeg(out var dir);
        var launch = 0;
        try
        {
            await using var service = new StreamService(_ =>
            {
                var n = Interlocked.Increment(ref launch);
                if (n == 1)
                {
                    return LongLivedProcess();
                }

                return StderrExitProcess("also-secret-also-key", 1);
            })
            {
                FfmpegPath = stub,
                AutoRepublishOnRtmpDisconnect = false,
                GracefulQuitDeadline = TimeSpan.FromMilliseconds(200),
                ForcedExitDeadline = TimeSpan.FromSeconds(2),
                DrainDeadline = TimeSpan.FromSeconds(2)
            };

            var alsoFailed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            service.Lanes.Changed += () =>
            {
                if (service.Lanes.Also?.Status == StreamStatus.Failed)
                {
                    alsoFailed.TrySetResult();
                }
            };

            var start = service.StartAsync(DualConfig());
            await alsoFailed.Task.WaitAsync(TimeSpan.FromSeconds(15));
            await Task.Delay(200);

            Assert.DoesNotContain("also-secret-also-key", service.LastAlsoStderrRedacted, StringComparison.Ordinal);
            Assert.DoesNotContain("also-secret-also-key", service.LastStderrRedacted, StringComparison.Ordinal);
            Assert.Contains("***", service.LastAlsoStderrRedacted, StringComparison.Ordinal);

            await service.StopAsync();
            await start;
        }
        finally
        {
            DeleteQuietly(dir);
        }
    }

    private static StreamConfig DualConfig() => new()
    {
        ServerUrl = "rtmp://localhost/live",
        StreamKey = "primary-key",
        Destination = OutputDestination.LocalTest,
        AlsoSendTo = OutputDestination.YouTube,
        AlsoServerUrl = "rtmps://a.rtmps.youtube.com/live2",
        AlsoStreamKey = "also-key",
        Encoder = "x264",
        // Skip live FFmpeg -encoders probe against the stub binary.
        ResolvedFfmpegEncoder = "libx264",
        BitrateKbps = 2500
    };

    private static Process LongLivedProcess()
    {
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
        return alive;
    }

    private static Process ExitProcess(int code)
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
        dying.StartInfo.ArgumentList.Add("exit " + code);
        return dying;
    }

    private static Process StderrExitProcess(string stderr, int code)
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
        dying.StartInfo.ArgumentList.Add("[Console]::Error.WriteLine('" + stderr.Replace("'", "''") + "'); exit " + code);
        return dying;
    }

    private static int CountOccurrences(string haystack, string needle)
    {
        var count = 0;
        var index = 0;
        while ((index = haystack.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += needle.Length;
        }

        return count;
    }

    private static string CreateStubFfmpeg(out string dir)
    {
        dir = Path.Combine(Path.GetTempPath(), "pulsecast-m52-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "ffmpeg.exe");
        File.WriteAllText(path, "stub");
        return path;
    }

    private static void DeleteQuietly(string dir)
    {
        try
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
        catch
        {
            // ignore
        }
    }
}
