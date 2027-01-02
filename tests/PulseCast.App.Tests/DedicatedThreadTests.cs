using System.Diagnostics;
using PulseCast.App.Capture;
using PulseCast.App.Capture.Wasapi;
using PulseCast.App.Models;
using PulseCast.App.Services;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>
/// Loops that block for a whole session must not hold thread pool workers.
/// On small machines that starved the capture pumps and stalled start and stop.
/// </summary>
public sealed class DedicatedThreadTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("pulsecast-threads-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* ignore */ }
    }

    [Theory]
    [InlineData(AudioEndpointRole.Microphone)]
    [InlineData(AudioEndpointRole.Loopback)]
    public async Task WasapiPump_RunsOffTheThreadPool(AudioEndpointRole role)
    {
        // An unknown device id ends the pump at once without opening any hardware.
        await using var source = new WasapiCaptureSource(new AudioEndpointInfo("pulsecast-missing-device", "Missing", role, IsDefault: false));
        await using var session = new CaptureSession(null, null, null);
        var onPool = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        source.DeviceLost += () => onPool.TrySetResult(Thread.CurrentThread.IsThreadPoolThread);

        await source.StartAsync(session.MicrophoneQueue, session.Privacy, session.Copies, CancellationToken.None);

        Assert.False(await onPool.Task.WaitAsync(TimeSpan.FromSeconds(10)));
        await source.StopAsync();
    }

    [Fact(Timeout = 25000)]
    public async Task EncoderOutput_IsReadOffTheThreadPool()
    {
        var stub = Path.Combine(_dir, "ffmpeg.exe");
        File.WriteAllText(stub, "stub");
        await using var service = new StreamService(info => new Process
        {
            StartInfo = new ProcessStartInfo(
                "cmd.exe",
                "/c echo frame=42& echo progress=continue& echo stub-note 1>&2& choice /c q /n > nul & exit 0")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            },
            EnableRaisingEvents = true
        })
        {
            FfmpegPath = stub,
            AllowEncoderFallback = false
        };
        var onPool = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        service.ProgressChanged += _ => onPool.TrySetResult(Thread.CurrentThread.IsThreadPoolThread);

        await service.StartAsync(new StreamConfig
        {
            ServerUrl = "rtmp://localhost/live",
            StreamKey = "dummy-key",
            Destination = OutputDestination.LocalTest,
            AlsoSendTo = OutputDestination.RecordToThisPc,
            LocalRecordingPath = Path.Combine(_dir, "main.mp4"),
            Encoder = EncoderLabels.Nvenc,
            ResolvedFfmpegEncoder = "h264_nvenc",
            BitrateKbps = 2500
        });
        Assert.True(service.Status == StreamStatus.Running, service.LastFailure);

        Assert.False(await onPool.Task.WaitAsync(TimeSpan.FromSeconds(10)));
        var drains = service.DrainTasks;
        Assert.Equal(4, drains.Length);
        Assert.All(drains, drain => Assert.True(drain!.CreationOptions.HasFlag(TaskCreationOptions.LongRunning)));

        await service.StopAsync();
        Assert.Contains("stub-note", service.LastStderrRedacted);
        Assert.Contains("stub-note", service.LastAlsoStderrRedacted);
    }
}
