using System.IO.Pipes;
using PulseCast.App.Capture;
using PulseCast.App.Tests.Fakes;
using Xunit;

namespace PulseCast.App.Tests;

[Collection(VerticalRecordingCollection.Name)]
public sealed class StallBlameTests : IDisposable
{
    private const int W = 320, H = 180;
    private readonly List<Stream> _clients = [];

    public void Dispose()
    {
        foreach (var c in _clients) PipeTestIo.Close(c);
    }

    [Theory(Timeout = 20000)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReplacingPipes_LeavesNoConnectionAttemptBehind(bool vertical)
    {
        await using var session = Session();
        await session.StartAsync();
        await using var bridge = Bridge(session);
        bridge.BeginAccept();
        string[] old = vertical
            ? [bridge.VerticalVideoPipePath!, bridge.VerticalAudioPipePath!]
            : [bridge.VideoPipePath, bridge.AudioPipePath];
        if (vertical)
        {
            Drain(Connect(bridge.VideoPipePath), _ => { });
            Drain(Connect(bridge.AudioPipePath), _ => { });
        }

        var clients = old.Select(Connect).ToArray();
        await bridge.CompleteConnectAndPumpAsync(TimeSpan.FromSeconds(5));
        foreach (var c in clients) await Block(c);
        foreach (var c in clients) PipeTestIo.Close(c); // The encoder exited.
        await Task.Delay(200);

        if (vertical) bridge.ReopenVerticalPipes();
        else bridge.ReopenLandscapePipes();

        // An attempt that was given up but never stopped would connect here.
        foreach (var path in old)
        {
            using var server = new NamedPipeServerStream(
                path[@"\\.\pipe\".Length..], PipeDirection.Out, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
            var accepted = server.WaitForConnectionAsync();
            await Task.WhenAny(accepted, Task.Delay(700));
            Assert.False(accepted.IsCompleted, "A connection attempt from the old pipe is still running.");
        }
    }

    [Theory(Timeout = 20000)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public async Task HealthyLane_IsSpared_EvenWhenItsWriteBeganFirst(bool stallVertical, bool healthyWaitsForAudio)
    {
        await using var session = Session();
        await session.StartAsync();
        await using var bridge = Bridge(session);
        var limit = TimeSpan.FromSeconds(2);
        var blamed = new[] { Signal(), Signal() };
        var healthy = stallVertical ? 0 : 1;
        var stalled = 1 - healthy;
        bridge.WatchLaneWrites(false, limit, () => blamed[0].TrySetResult());
        bridge.WatchLaneWrites(true, limit, () => blamed[1].TrySetResult());
        bridge.BeginAccept();
        try
        {
            string[] video = [bridge.VideoPipePath, bridge.VerticalVideoPipePath!];
            string[] audio = [bridge.AudioPipePath, bridge.VerticalAudioPipePath!];
            // Both pumps start only once the landscape client connects.
            var healthyVideo = Connect(video[healthy]);
            var healthyAudio = Connect(audio[healthy]);
            var healthyBlocked = healthyWaitsForAudio ? healthyVideo : healthyAudio;
            var healthyFree = healthyWaitsForAudio ? healthyAudio : healthyVideo;
            var stalledPath = healthyWaitsForAudio ? audio[stalled] : video[stalled];
            var stalledOther = healthyWaitsForAudio ? video[stalled] : audio[stalled];

            // Like FFmpeg, the healthy client reads the blocked stream only after the other arrives.
            long fed = 0, resumed = 0;
            var need = long.MaxValue;
            Drain(healthyFree, n => Interlocked.Add(ref fed, n));

            Stream? stalledClient = null;
            if (stallVertical)
            {
                await Block(healthyBlocked);
                await Task.Delay(300);

                stalledClient = Connect(stalledPath);
            }
            else
            {
                var starter = Connect(stalledOther);
                Drain(starter, _ => { });
                await Block(healthyBlocked);
                await Task.Delay(300);

                stalledClient = Connect(stalledPath);
            }

            await Block(stalledClient);
            await Task.Delay(200);
            Interlocked.Exchange(ref need, Interlocked.Read(ref fed));
            _ = Task.Run(async () =>
            {
                while (Interlocked.Read(ref fed) <= Interlocked.Read(ref need)) await Task.Delay(10);
                Drain(healthyBlocked, n => Interlocked.Add(ref resumed, n));
            });

            await Task.WhenAny(blamed[0].Task, blamed[1].Task).WaitAsync(TimeSpan.FromSeconds(10));
            Assert.False(blamed[healthy].Task.IsCompleted, "The healthy lane was blamed.");
            PipeTestIo.Close(stalledClient);
            await WaitFor(() => Interlocked.Read(ref resumed) > 0);
            await Task.Delay(limit + TimeSpan.FromSeconds(1));
            Assert.False(blamed[healthy].Task.IsCompleted, "The healthy lane was blamed later.");
        }
        finally
        {
            await bridge.StopAsync();
        }
    }

    [Theory(Timeout = 20000)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task VideoEncoderLostDuringTheCheck_DoesNotEndTheOtherLane(bool replacePipes)
    {
        await using var session = Session();
        await session.StartAsync();
        await using var bridge = Bridge(session);
        var limit = TimeSpan.FromSeconds(2);
        var primary = Signal();
        bridge.WatchLaneWrites(false, limit, () => primary.TrySetResult());
        bridge.WatchLaneWrites(true, limit, () => { });
        bridge.BeginAccept();
        try
        {
            Drain(Connect(bridge.VideoPipePath), _ => { });
            var audio = Connect(bridge.AudioPipePath);
            await Block(audio);
            var verticalAudio = Connect(bridge.VerticalAudioPipePath!);
            var vertical = Connect(bridge.VerticalVideoPipePath!);
            await Block(vertical);

            // Audio reaching this lane means the check has begun.
            await Block(verticalAudio);
            Drain(verticalAudio, _ => { });
            if (replacePipes) bridge.ReopenVerticalPipes();
            else PipeTestIo.Close(vertical);
            Drain(audio, _ => { });

            await Task.Delay(limit);
            Assert.False(primary.Task.IsCompleted, "A failed write was taken for recovery.");
        }
        finally
        {
            await bridge.StopAsync();
        }
    }

    private static CaptureSession Session() => new(
        new FakeVideoCaptureSource(W, H, 10, 20, 30, TimeSpan.FromMinutes(5)),
        new FakeAudioCaptureSource(AudioEndpointRole.Microphone), null);

    private static CapturePipeBridge Bridge(CaptureSession session) => new(
        session, W, H, layers: new PreviewLayerGraph(),
        verticalCanvas: new VerticalCanvas(360, 640), publishVertical: true);

    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private Stream Connect(string path)
    {
        var client = PipeTestIo.Connect(path);
        _clients.Add(client);
        return client;
    }

    // One byte shows the write has begun. The rest stays unread.
    private static async Task Block(Stream client) =>
        Assert.Equal(1, await PipeTestIo.ReadExactAsync(client, new byte[1], PipeTestIo.DefaultReadTimeout));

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

    private static async Task WaitFor(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(6);
        while (!condition() && DateTime.UtcNow < deadline) await Task.Delay(20);
        Assert.True(condition(), "The healthy lane did not resume.");
    }
}
