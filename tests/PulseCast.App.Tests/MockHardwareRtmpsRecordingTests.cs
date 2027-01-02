using PulseCast.App.Models;
using PulseCast.App.Services;
using PulseCast.App.Tests.Fakes;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>
/// Milestone 1.5 mock RTMPS / Save-a-copy / reconnect checks. Launch arguments
/// and redaction are verified without a live ingest endpoint.
/// </summary>
public class MockHardwareRtmpsRecordingTests
{
    [Fact]
    public async Task StartAsync_Rtmps_AddsTlsVerifyFlags_AndRedactsStreamKey()
    {
        var stub = MockHardwareHarness.CreateStubFfmpeg(out var dir);
        var captured = new List<string[]>();
        StreamService? service = null;
        try
        {
            service = MockHardwareHarness.CreateIdleService(stub, captured);
            var config = MockHardwareHarness.SyntheticConfig(
                EncoderLabels.Windows,
                resolved: "h264_mf",
                serverUrl: "rtmps://ingest.example.com/app");
            config.TlsCaFilePath = Path.Combine(dir, "ca.pem");

            await service.StartAsync(config);
            Assert.Equal(StreamStatus.Running, service.Status);

            var args = captured.Single();
            Assert.Contains("-tls_verify", args);
            Assert.Equal("1", args[Array.IndexOf(args, "-tls_verify") + 1]);
            Assert.Contains("-verifyhost", args);
            Assert.Equal("ingest.example.com", args[Array.IndexOf(args, "-verifyhost") + 1]);
            Assert.Contains("-ca_file", args);
            Assert.Contains(args, a => a.Contains(MockHardwareHarness.SecretStreamKey, StringComparison.Ordinal));

            Assert.DoesNotContain(MockHardwareHarness.SecretStreamKey, service.LaunchArgumentsRedacted, StringComparison.Ordinal);
            Assert.Contains("tls_verify", service.LaunchArgumentsRedacted, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("rtmps://", service.LaunchArgumentsRedacted, StringComparison.OrdinalIgnoreCase);

            await service.StopAsync();
        }
        finally
        {
            await MockHardwareHarness.DisposeQuietly(service, dir: dir);
        }
    }

    [Fact]
    public async Task StartAsync_SaveACopy_UsesTeeMuxer_AndCreatesRecordingDirectory()
    {
        var stub = MockHardwareHarness.CreateStubFfmpeg(out var dir);
        var captured = new List<string[]>();
        StreamService? service = null;
        var recordingDir = Path.Combine(dir, "Videos", "PulseCast");
        var recordingPath = Path.Combine(recordingDir, "session.mp4");
        try
        {
            Assert.False(Directory.Exists(recordingDir));
            service = MockHardwareHarness.CreateIdleService(stub, captured);
            var config = MockHardwareHarness.SyntheticConfig(EncoderLabels.Windows, resolved: "h264_mf");
            config.RecordLocally = true;
            config.LocalRecordingPath = recordingPath;

            await service.StartAsync(config);
            Assert.Equal(StreamStatus.Running, service.Status);
            Assert.True(Directory.Exists(recordingDir));

            var args = captured.Single().ToList();
            Assert.Equal("-y", args[0]);
            Assert.DoesNotContain("-nostdin", args);
            var teeIndex = args.IndexOf("tee");
            Assert.True(teeIndex > 0);
            var spec = args[teeIndex + 1];
            Assert.Contains("[f=flv:onfail=abort]", spec, StringComparison.Ordinal);
            Assert.Contains("[f=mp4:movflags=+faststart:onfail=abort]", spec, StringComparison.Ordinal);
            Assert.Contains("session.mp4", spec, StringComparison.Ordinal);
            Assert.Equal(1, args.Count(a => a == "-c:v"));

            Assert.DoesNotContain(MockHardwareHarness.SecretStreamKey, service.LaunchArgumentsRedacted, StringComparison.Ordinal);

            await service.StopAsync();
        }
        finally
        {
            await MockHardwareHarness.DisposeQuietly(service, dir: dir);
        }
    }

    [Fact]
    public async Task StartAsync_RtmpsSaveACopy_PutsTlsOnFlvSlaveOnly_AndRedactsKey()
    {
        var stub = MockHardwareHarness.CreateStubFfmpeg(out var dir);
        var captured = new List<string[]>();
        StreamService? service = null;
        try
        {
            service = MockHardwareHarness.CreateIdleService(stub, captured);
            var config = MockHardwareHarness.SyntheticConfig(
                EncoderLabels.Windows,
                resolved: "h264_mf",
                serverUrl: "rtmps://ingest.example.com/app");
            config.RecordLocally = true;
            config.LocalRecordingPath = Path.Combine(dir, "copy.mp4");

            await service.StartAsync(config);
            var args = captured.Single().ToList();
            Assert.DoesNotContain("-tls_verify", args);
            var spec = args[args.IndexOf("tee") + 1];
            Assert.Contains("tls_verify=1", spec, StringComparison.Ordinal);
            Assert.Contains("verifyhost=ingest.example.com", spec, StringComparison.Ordinal);
            var mp4 = spec.Split('|')[1];
            Assert.DoesNotContain("tls_verify", mp4, StringComparison.Ordinal);
            Assert.DoesNotContain(MockHardwareHarness.SecretStreamKey, service.LaunchArgumentsRedacted, StringComparison.Ordinal);

            await service.StopAsync();
        }
        finally
        {
            await MockHardwareHarness.DisposeQuietly(service, dir: dir);
        }
    }

    [Fact(Timeout = 20000)]
    public async Task SimulatedRtmpDisconnect_ReconnectsAndKeepsStreamKeyOutOfDiagnostics()
    {
        var stub = MockHardwareHarness.CreateStubFfmpeg(out var dir);
        var launch = 0;
        var captured = new List<string[]>();
        StreamService? service = null;
        try
        {
            var runningAgain = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var sawRunning = 0;
            service = new StreamService(info =>
            {
                captured.Add(info.ArgumentList.ToArray());
                var n = Interlocked.Increment(ref launch);
                if (n == 1)
                {
                    return MockHardwareHarness.CreateExitProcess(info, FfmpegExitMessage.Wsaeconnaborted);
                }

                return MockHardwareHarness.CreateIdleProcess();
            })
            {
                FfmpegPath = stub,
                AutoRepublishOnRtmpDisconnect = true,
                RepublishBackoff = TimeSpan.Zero,
                GracefulQuitDeadline = TimeSpan.FromMilliseconds(200),
                ForcedExitDeadline = TimeSpan.FromSeconds(2),
                DrainDeadline = TimeSpan.FromMilliseconds(200)
            };

            service.StatusChanged += status =>
            {
                if (status == StreamStatus.Running && Interlocked.Increment(ref sawRunning) >= 2)
                {
                    runningAgain.TrySetResult();
                }
            };

            var config = MockHardwareHarness.SyntheticConfig(
                EncoderLabels.Windows,
                resolved: "h264_mf",
                serverUrl: "rtmps://ingest.example.com/app");
            var start = service.StartAsync(config);
            try
            {
                await runningAgain.Task.WaitAsync(TimeSpan.FromSeconds(10));
            }
            catch (TimeoutException)
            {
                Assert.Fail(
                    $"No reconnect within 10 s. launches={Volatile.Read(ref launch)} running={Volatile.Read(ref sawRunning)} " +
                    $"status={service.Status} start={start.Status} failure={service.LastFailure} stderr={service.LastStderrRedacted}");
            }

            Assert.Equal(2, launch);
            Assert.Equal(StreamStatus.Running, service.Status);
            Assert.Equal(2, captured.Count);
            Assert.Contains("-tls_verify", captured[1]);
            Assert.DoesNotContain(MockHardwareHarness.SecretStreamKey, service.LaunchArgumentsRedacted, StringComparison.Ordinal);
            Assert.DoesNotContain(MockHardwareHarness.SecretStreamKey, service.LastFailure ?? string.Empty, StringComparison.Ordinal);

            await service.StopAsync();
            await start;
            Assert.Equal(StreamStatus.Stopped, service.Status);
        }
        finally
        {
            await MockHardwareHarness.DisposeQuietly(service, dir: dir);
        }
    }
}
