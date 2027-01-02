using System.Collections.Concurrent;
using System.Diagnostics;
using PulseCast.App.Capture;
using PulseCast.App.Models;
using PulseCast.App.Services;
using PulseCast.App.Tests.Fakes;
using Xunit;

namespace PulseCast.App.Tests;

[Collection(VerticalRecordingCollection.Name)]
public sealed class ReconnectStallTests : IDisposable
{
    private const int W = 320, H = 180;
    private readonly string _stub;
    private readonly string _dir;
    private readonly ConcurrentQueue<Launch> _launches = new();

    private sealed record Launch(Process Process, Stream? Video, Stream? Audio, bool Vertical, string Output);

    public ReconnectStallTests() => _stub = MockHardwareHarness.CreateStubFfmpeg(out _dir);

    public void Dispose()
    {
        foreach (var l in _launches)
        {
            if (l.Video is not null) PipeTestIo.Close(l.Video);
            if (l.Audio is not null) PipeTestIo.Close(l.Audio);
        }

        MockHardwareHarness.DeleteQuietly(_dir);
    }

    [Fact(Timeout = 25000)]
    public async Task Reconnect_OnAStaticScreen_SendsTheLastFrame()
    {
        await using var service = Service();
        await using var session = StaticSession();
        await service.StartAsync(MockHardwareHarness.CaptureConfig(W, H), captureSession: session);
        Assert.Equal(10, await ReadBlue(_launches.Single()));

        // A third bridge proves the frame survives more than one reconnect.
        for (var i = 1; i <= 2; i++)
        {
            var process = _launches.ElementAt(i - 1).Process;
            // The launch is recorded before its process starts.
            await WaitFor(() => { try { return process.Id > 0; } catch (InvalidOperationException) { return false; } });
            process.Kill(entireProcessTree: true);
            var count = i + 1;
            await WaitFor(() => _launches.Count == count);
            Assert.Equal(10, await ReadBlue(_launches.ElementAt(i)));
        }
    }

    [Fact(Timeout = 25000)]
    public async Task EncoderFallback_OnAStaticScreen_SendsTheLastFrame()
    {
        await using var service = Service(fallback: true);
        await using var session = StaticSession();
        var config = MockHardwareHarness.CaptureConfig(W, H);
        config.Encoder = EncoderLabels.Qsv;
        config.ResolvedFfmpegEncoder = "h264_qsv";
        await service.StartAsync(config, captureSession: session);
        Assert.True(service.Status == StreamStatus.Running, service.LastFailure);
        Assert.Equal(2, _launches.Count);
        Assert.Equal(10, await ReadBlue(_launches.ElementAt(1)));
    }

    [Theory(Timeout = 20000)]
    [InlineData(0)] // Privacy off while the old bridge runs.
    [InlineData(1)] // Privacy off between the two bridges.
    [InlineData(2)] // Privacy off before the new bridge connects.
    public async Task ReplacementBridge_NeverSendsAFrameFromBeforePrivacyOff(int when)
    {
        await using var session = StaticSession();
        await session.StartAsync();
        var first = new CapturePipeBridge(session, W, H);
        first.BeginAccept();
        var client = PipeTestIo.Connect(first.VideoPipePath);
        var frame = new byte[W * H * 4];
        Assert.Equal(frame.Length, await PipeTestIo.ReadExactAsync(client, frame, PipeTestIo.DefaultReadTimeout));

        void HideAndResume()
        {
            session.PrivacyOff();
            session.Privacy.EnableCapture();
        }

        if (when == 0) HideAndResume();
        await first.DisposeAsync();
        PipeTestIo.Close(client);
        if (when == 1) HideAndResume();

        await using var second = new CapturePipeBridge(session, W, H);
        second.BeginAccept();
        if (when == 2) HideAndResume();
        var next = PipeTestIo.Connect(second.VideoPipePath);
        try
        {
            var read = next.ReadAsync(frame, 0, 1);
            await Task.Delay(400);
            Assert.False(read.IsCompleted, "A frame from before privacy off was sent.");

            session.VideoQueue.TryEnqueue(new VideoFrameSample(W, H, 0, 1, SyntheticFrames.Solid(W, H, 99, 20, 30)));
            Assert.Equal(1, await read.WaitAsync(PipeTestIo.DefaultReadTimeout));
            Assert.Equal(99, frame[0]);
        }
        finally
        {
            await second.StopAsync();
            PipeTestIo.Close(next);
        }
    }

    [Theory(Timeout = 28000)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StalledOutput_IsEndedAndReconnected_WhileTheOtherContinues(bool stallVertical)
    {
        await using var service = Service(realRetry: true);
        service.OutputStallLimit = TimeSpan.FromSeconds(4);
        await using var session = StaticSession();
        var config = MockHardwareHarness.CaptureConfig(W, H);
        config.AlsoSendTo = OutputDestination.CustomRtmp;
        config.AlsoServerUrl = "rtmp://localhost/live";
        config.AlsoStreamKey = "second-dummy";
        await service.StartAsync(config, captureSession: session);
        Assert.True(service.Status == StreamStatus.Running, service.LastFailure);

        var stalled = _launches.Single(l => l.Vertical == stallVertical);
        var healthy = _launches.Single(l => l.Vertical != stallVertical);
        long received = 0;
        Drain(healthy.Video!, n => Interlocked.Add(ref received, n));
        Drain(healthy.Audio!, _ => { });

        string Why() => $"{service.Lanes.Primary.Status} {service.Lanes.Primary.LastFailure} / {service.Lanes.Also!.Status} {service.Lanes.Also.LastFailure} / {string.Join(",", _launches.Select(l => l.Vertical))} / {Interlocked.Read(ref received)}";
        await WaitFor(() => _launches.Count(l => l.Vertical == stallVertical) >= 2, Why);
        var again = _launches.Where(l => l.Vertical == stallVertical).ElementAt(1);
        Assert.NotNull(again.Video);
        Assert.NotNull(again.Audio);
        long recovered = 0;
        Drain(again.Video, n => Interlocked.Add(ref recovered, n));
        Drain(again.Audio, _ => { });
        var frameBytes = (stallVertical ? service.Vertical.Width * service.Vertical.Height : W * H) * 4;
        await WaitFor(() => Interlocked.Read(ref recovered) >= frameBytes, () => "The replacement output got no video frame.");

        var seen = Interlocked.Read(ref received);
        await WaitFor(() => Interlocked.Read(ref received) > seen, Why);
        Assert.False(healthy.Process.HasExited);
        Assert.Single(_launches, l => l.Vertical != stallVertical);
    }

    [Fact(Timeout = 20000)]
    public async Task VerticalWriteBlockedBeforeTheWatch_IsStillTimed()
    {
        await using var session = StaticSession();
        await session.StartAsync();
        await using var bridge = new CapturePipeBridge(
            session, W, H, layers: new PreviewLayerGraph(),
            verticalCanvas: new VerticalCanvas(360, 640), publishVertical: true);
        bridge.BeginAccept();
        var landscape = PipeTestIo.Connect(bridge.VideoPipePath);
        var vertical = PipeTestIo.Connect(bridge.VerticalVideoPipePath!);
        try
        {
            Drain(landscape, _ => { });
            // One byte shows the write has begun. The rest stays unread.
            Assert.Equal(1, await PipeTestIo.ReadExactAsync(vertical, new byte[1], PipeTestIo.DefaultReadTimeout));

            var stalled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            bridge.WatchLaneWrites(vertical: true, TimeSpan.FromMilliseconds(200), () => stalled.TrySetResult());
            await stalled.Task.WaitAsync(TimeSpan.FromSeconds(4));
        }
        finally
        {
            await bridge.StopAsync();
            PipeTestIo.Close(landscape);
            PipeTestIo.Close(vertical);
        }
    }

    [Fact(Timeout = 20000)]
    public async Task OnlyTheLaneThatStoppedReading_IsBlamed()
    {
        await using var session = StaticSession();
        await session.StartAsync();
        await using var bridge = new CapturePipeBridge(
            session, W, H, layers: new PreviewLayerGraph(),
            verticalCanvas: new VerticalCanvas(360, 640), publishVertical: true);
        var limit = TimeSpan.FromSeconds(2);
        var first = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bridge.WatchLaneWrites(vertical: false, limit, () => first.TrySetResult());
        bridge.WatchLaneWrites(vertical: true, limit, () => second.TrySetResult());
        bridge.BeginAccept();
        var clients = new List<Stream>();
        try
        {
            var landscape = PipeTestIo.Connect(bridge.VideoPipePath);
            clients.Add(landscape);
            Drain(landscape, _ => { });
            var audio = PipeTestIo.Connect(bridge.AudioPipePath);
            clients.Add(audio);
            await Task.Delay(500); // Landscape audio blocks first.

            // Like FFmpeg starved of audio, this client reads video only once audio arrives.
            var verticalAudio = PipeTestIo.Connect(bridge.VerticalAudioPipePath!);
            clients.Add(verticalAudio);
            var vertical = PipeTestIo.Connect(bridge.VerticalVideoPipePath!);
            clients.Add(vertical);
            Assert.Equal(1, await PipeTestIo.ReadExactAsync(vertical, new byte[1], PipeTestIo.DefaultReadTimeout));
            var stopReading = 0;
            _ = Task.Run(async () =>
            {
                await PipeTestIo.ReadExactAsync(verticalAudio, new byte[1], PipeTestIo.DefaultReadTimeout);
                Drain(verticalAudio, _ => { });
                var buffer = new byte[1 << 16];
                try { while (Volatile.Read(ref stopReading) == 0 && await vertical.ReadAsync(buffer) > 0) { } }
                catch (Exception) { /* closed */ }
            });

            await first.Task.WaitAsync(TimeSpan.FromSeconds(6));
            await Task.Delay(1000);
            Assert.False(second.Task.IsCompleted, "The lane that was only waiting was blamed too.");
            // A lane that stays blocked afterwards is still caught.
            Volatile.Write(ref stopReading, 1);
            await second.Task.WaitAsync(TimeSpan.FromSeconds(6));
        }
        finally
        {
            await bridge.StopAsync();
            foreach (var c in clients) PipeTestIo.Close(c);
        }
    }

    [Fact(Timeout = 20000)]
    public async Task StalledRecorder_DoesNotEndThePrimary()
    {
        await using var service = Service(realRetry: true);
        // Both limits are 15 s in the product. Here the primary's is sure to expire first.
        service.OutputStallLimit = TimeSpan.FromSeconds(2);
        service.VerticalStallLimit = TimeSpan.FromSeconds(3);
        await using var session = StaticSession();
        var config = MockHardwareHarness.CaptureConfig(W, H);
        config.AlsoSendTo = OutputDestination.RecordToThisPc;
        config.LocalRecordingPath = Path.Combine(_dir, "main.mp4");
        await service.StartAsync(config, captureSession: session);
        Assert.True(service.Status == StreamStatus.Running, service.LastFailure);

        var primary = _launches.Single(l => !l.Vertical);
        var recorder = _launches.Single(l => l.Vertical);
        // The primary reads video only once audio gets past the recorder.
        long fed = 0;
        Drain(primary.Audio!, n => Interlocked.Add(ref fed, n));
        Assert.Equal(1, await PipeTestIo.ReadExactAsync(primary.Video!, new byte[1], PipeTestIo.DefaultReadTimeout));
        Assert.Equal(1, await PipeTestIo.ReadExactAsync(recorder.Audio!, new byte[1], PipeTestIo.DefaultReadTimeout));
        await Task.Delay(300);
        var need = Interlocked.Read(ref fed);
        await WaitFor(() => Interlocked.Read(ref fed) > need || _launches.Count > 2);
        Assert.True(_launches.Count == 2, "The healthy primary was ended.");
        Drain(primary.Video!, _ => { });

        await WaitFor(() => service.Lanes.Also!.Status == StreamStatus.Failed);
        Assert.Equal(VerticalRecording.StalledMessage, service.Lanes.Also!.LastFailure);
        Assert.False(primary.Process.HasExited);
        Assert.Equal(2, _launches.Count);
    }

    [Fact(Timeout = 20000)]
    public async Task SingleOutput_IsNotWatched()
    {
        await using var service = Service(realRetry: true);
        service.OutputStallLimit = TimeSpan.FromMilliseconds(200);
        await using var session = StaticSession();
        await service.StartAsync(MockHardwareHarness.CaptureConfig(W, H), captureSession: session);
        await Task.Delay(1000);
        Assert.False(_launches.Single().Process.HasExited);
    }

    [Theory(Timeout = 20000)]
    [InlineData(null, "movflags=+faststart:")]
    [InlineData(OutputDestination.CustomRtmp, "movflags=+frag_keyframe+delay_moov+default_base_moof:flush_packets=1:")]
    [InlineData(OutputDestination.RecordToThisPc, "movflags=+frag_keyframe+delay_moov+default_base_moof:flush_packets=1:")]
    public async Task LocalCopy_IsFragmentedOnlyWhenWatched(string? also, string expected)
    {
        await using var service = Service();
        await using var session = StaticSession();
        var config = MockHardwareHarness.CaptureConfig(W, H);
        config.RecordLocally = true;
        config.LocalRecordingPath = Path.Combine(_dir, "copy.mp4");
        if (also is not null)
        {
            config.AlsoSendTo = also;
            if (also == OutputDestination.CustomRtmp)
            {
                config.AlsoServerUrl = "rtmp://localhost/live";
                config.AlsoStreamKey = "second-dummy";
            }
        }

        await service.StartAsync(config, captureSession: session);
        Assert.True(service.Status == StreamStatus.Running, service.LastFailure);
        Assert.Contains(expected, _launches.First().Output);
    }

    private StreamService Service(bool fallback = false, bool realRetry = false) => new(info =>
    {
        var args = info.ArgumentList.ToList();
        var pipes = args.Where(a => a.StartsWith(@"\\.\pipe\", StringComparison.Ordinal)).ToArray();
        var vertical = pipes[0].Contains("pulsecast-vv-");
        var video = PipeTestIo.Connect(pipes[0], 2000);
        // Only the simulated encoder failure leaves audio unopened.
        var audio = fallback && _launches.IsEmpty ? null : PipeTestIo.Connect(pipes[1], 2000);

        info.ArgumentList.Clear();
        info.FileName = "ping.exe";
        info.Arguments = "127.0.0.1 -n 60";
        var process = new Process { StartInfo = info, EnableRaisingEvents = true };
        var launch = new Launch(process, video, audio, vertical, args[^1]);
        process.Exited += (_, _) =>
        {
            PipeTestIo.Close(video);
            if (audio is not null) PipeTestIo.Close(audio);
        };
        _launches.Enqueue(launch);
        if (fallback && _launches.Count == 1)
        {
            // Take one frame, then fail before opening audio.
            _ = Task.Run(async () =>
            {
                await ReadBlue(launch);
                await WaitFor(() => { try { return process.Id > 0; } catch (InvalidOperationException) { return false; } });
                process.Kill(entireProcessTree: true);
            });
        }

        return process;
    })
    {
        FfmpegPath = _stub,
        AllowEncoderFallback = fallback,
        RepublishBackoff = TimeSpan.FromMilliseconds(50),
        GracefulQuitDeadline = TimeSpan.FromMilliseconds(50),
        ForcedExitDeadline = TimeSpan.FromSeconds(2),
        DrainDeadline = TimeSpan.FromMilliseconds(200),
        TransientDisconnectOverride = realRetry ? null : code => code != 0
    };

    private static CaptureSession StaticSession() => new(
        new FakeVideoCaptureSource(W, H, 10, 20, 30, TimeSpan.FromMinutes(5)),
        new FakeAudioCaptureSource(AudioEndpointRole.Microphone), null);

    private static async Task<byte> ReadBlue(Launch launch)
    {
        var frame = new byte[W * H * 4];
        Assert.Equal(frame.Length, await PipeTestIo.ReadExactAsync(launch.Video!, frame, TimeSpan.FromSeconds(4)));
        return frame[0];
    }

    private static void Drain(Stream pipe, Action<int> onRead) => _ = Task.Run(async () =>
    {
        var buffer = new byte[1 << 16];
        try
        {
            int n;
            while ((n = await pipe.ReadAsync(buffer)) > 0) onRead(n);
        }
        catch (Exception) { /* closed */ }
    });

    private static async Task WaitFor(Func<bool> condition, Func<string>? why = null)
    {
        var deadline = DateTime.UtcNow.AddSeconds(12);
        while (!condition() && DateTime.UtcNow < deadline) await Task.Delay(20);
        Assert.True(condition(), why?.Invoke());
    }
}
