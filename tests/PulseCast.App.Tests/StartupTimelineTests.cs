using System.Diagnostics;
using System.Text.Json;
using PulseCast.App.Capture;
using PulseCast.App.Capture.Phone;
using PulseCast.App.Services;
using PulseCast.App.Tests.Fakes;
using PulseCast.App.Validation;
using Xunit;

namespace PulseCast.App.Tests;

public class StartupTimelineTests
{
    private const long Ms = 10_000;
    private const int Size = 128;

    [Fact]
    public void Startup_RealignsAfterStall_UntilOutputSettles()
    {
        var timeline = new StartupTimeline();
        timeline.RecordWrite(TimeSpan.FromMilliseconds(5), TimeSpan.Zero);
        Assert.False(timeline.TakeRealignment());

        timeline.RecordWrite(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
        Assert.True(timeline.TakeRealignment());
        Assert.False(timeline.TakeRealignment());

        timeline.RecordWrite(TimeSpan.Zero, TimeSpan.FromSeconds(1));
        timeline.RecordWrite(TimeSpan.Zero, TimeSpan.FromSeconds(3.5), audioDiscarded: true);
        Assert.True(timeline.Settling);
        timeline.RecordWrite(TimeSpan.Zero, TimeSpan.FromSeconds(3.5));
        Assert.False(timeline.Settling);

        timeline.RecordWrite(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5));
        Assert.False(timeline.TakeRealignment());
    }

    [Fact]
    public void Startup_GivesUpOnAnEncoderThatKeepsStalling()
    {
        var timeline = new StartupTimeline();
        for (var i = 0; i < StartupTimeline.MaxRealignments; i++)
        {
            timeline.RecordWrite(TimeSpan.FromMilliseconds(200), TimeSpan.FromSeconds(i));
            Assert.True(timeline.TakeRealignment());
        }

        timeline.RecordWrite(TimeSpan.FromMilliseconds(200), TimeSpan.FromSeconds(10));
        Assert.False(timeline.TakeRealignment());
        Assert.False(timeline.Settling);
    }

    [Fact]
    public void Pacer_Reanchor_DropsMissedSlots_ButKeepsRequestedLag()
    {
        var pacer = new CaptureFramePacer(10);
        pacer.DelayUntilEmit(TimeSpan.Zero);
        var now = TimeSpan.FromSeconds(3);
        pacer.DelayUntilEmit(now);

        pacer.Reanchor(now, TimeSpan.Zero);
        Assert.Equal(0, pacer.CatchUpFrames);
        Assert.Equal(0, pacer.SkippedFrames);
        Assert.Equal(TimeSpan.FromMilliseconds(100), pacer.DelayUntilEmit(now));

        pacer.Reanchor(now, TimeSpan.FromMilliseconds(300));
        Assert.Equal(3, pacer.CatchUpFrames);
    }

    [Fact]
    public async Task Align_DiscardsStalledAudio_AndFillsUpToVideoTime()
    {
        await using var session = NewSession();
        var audio = session.AudioPipeline;
        var owner = new object();
        audio.HoldOutput(owner);
        audio.SetSettling(owner, true);
        audio.BeginOutput(owner, 0);
        audio.Step(1, 10 * Ms);
        Assert.Equal(1, Take(audio, owner));

        audio.Step(1, 1000 * Ms); // The encoder read nothing for a second.
        Assert.Equal(0, session.Copies.DroppedAudioChunks);
        Assert.True(audio.NeedsAlignment);

        Assert.Equal(0, audio.Align(owner, 1000 * Ms, 60 * Ms));
        Assert.False(audio.NeedsAlignment);
        Assert.Equal(5, Take(audio, owner)); // 10 ms sent + 50 ms of silence.
        audio.Step(1, 1020 * Ms);
        Assert.Equal(2, Take(audio, owner));

        Assert.Equal(30 * Ms, audio.Align(owner, 1020 * Ms, 50 * Ms)); // 80 ms already sent.

        audio.SetSettling(owner, false);
        audio.Step(1, 3000 * Ms);
        Assert.True(session.Copies.DroppedAudioChunks > 0);
    }

    [Fact]
    public async Task Align_BeforeAudioConnects_SetsItsOrigin()
    {
        await using var session = NewSession();
        var audio = session.AudioPipeline;
        var owner = new object();
        audio.HoldOutput(owner);
        Assert.Equal(0, audio.Align(owner, 1000 * Ms, 50 * Ms));
        audio.BeginOutput(owner, 1010 * Ms);
        audio.Step(1, 1010 * Ms);
        Assert.Equal(6, Take(audio, owner));
        Assert.Equal(0, audio.Align(new object(), 0, 0));
    }

    [Fact]
    public async Task Bridge_StartupStall_IsNotFilledOrCountedAsDropped()
    {
        await using var session = new CaptureSession(null, new ManualSource(), null);
        await session.StartAsync();
        await using var bridge = new CapturePipeBridge(session, Size, Size, frameRate: 20);
        bridge.AlignStartupTimelines();
        bridge.BeginAccept();
        using var video = PipeTestIo.Connect(bridge.VideoPipePath);
        using var audio = PipeTestIo.Connect(bridge.AudioPipePath);
        session.VideoQueue.TryEnqueue(new VideoFrameSample(Size, Size, 0, 0, SyntheticFrames.Solid(Size, Size, 10, 0, 0)));
        var frame = new byte[Size * Size * 4];
        Assert.Equal(frame.Length, await PipeTestIo.ReadExactAsync(video, frame, PipeTestIo.DefaultReadTimeout));

        await Task.Delay(1500); // Longer than both the catch-up cap and the audio queue.

        var drain = Task.Run(async () =>
        {
            var buffer = new byte[4096];
            try { while (await audio.ReadAsync(buffer) > 0) { } } catch (Exception) { }
        });
        var telemetry = bridge.Compositor.Telemetry;
        var clock = Stopwatch.StartNew();
        while (telemetry.StartupRealignments == 0 || telemetry.FreshFrames < 6)
        {
            Assert.True(clock.Elapsed < PipeTestIo.DefaultReadTimeout, "Video did not resume.");
            Assert.Equal(frame.Length, await PipeTestIo.ReadExactAsync(video, frame, PipeTestIo.DefaultReadTimeout));
        }

        Assert.Equal(0, telemetry.SkippedFrames);
        Assert.Equal(0, session.Copies.DroppedAudioChunks);
        Assert.True(telemetry.RepeatedFrames < 20, $"{telemetry.RepeatedFrames} repeated frames.");

        var path = Path.Combine(Path.GetTempPath(), $"pc-{Guid.NewGuid():N}.json");
        try
        {
            telemetry.WriteSessionReport(session.Copies, path);
            using var json = JsonDocument.Parse(File.ReadAllText(path));
            Assert.True(json.RootElement.GetProperty("startup_realignments").GetInt64() >= 1);
            Assert.True(json.RootElement.GetProperty("stage_ms_mean").GetProperty("pipe_write").GetDouble() > 0);
        }
        finally
        {
            File.Delete(path);
        }

        await bridge.StopAsync();
        await drain;
    }

    [Fact]
    public async Task Bridge_StallDuringCatchUp_StillBringsVideoUpToAudio()
    {
        await using var session = new CaptureSession(null, new ManualSource(), null);
        await session.StartAsync();
        await using var bridge = new CapturePipeBridge(session, Size, Size, frameRate: 20);
        bridge.AlignStartupTimelines();
        bridge.IgnoreSlowCatchUpWrites();
        bridge.BeginAccept();
        using var video = PipeTestIo.Connect(bridge.VideoPipePath);
        using var audio = PipeTestIo.Connect(bridge.AudioPipePath);
        session.VideoQueue.TryEnqueue(new VideoFrameSample(Size, Size, 0, 0, SyntheticFrames.Solid(Size, Size, 10, 0, 0)));
        var frame = new byte[Size * Size * 4];
        long audioBytes = 0;
        var drain = Task.Run(async () =>
        {
            var buffer = new byte[4096];
            try
            {
                int n;
                while ((n = await audio.ReadAsync(buffer)) > 0) Interlocked.Add(ref audioBytes, n);
            }
            catch (Exception) { }
        });

        // Audio keeps flowing while video stalls, so the first realignment starts a catch-up.
        await Task.Delay(700);
        var telemetry = bridge.Compositor.Telemetry;
        var frames = 0;
        async Task Read()
        {
            Assert.Equal(frame.Length, await PipeTestIo.ReadExactAsync(video, frame, PipeTestIo.DefaultReadTimeout));
            frames++;
        }

        while (telemetry.StartupRealignments == 0 && frames < 40) await Read();
        await Task.Delay(300); // Stall inside that catch-up.

        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < 1000) await Read();
        var videoMs = frames * 50.0;
        var audioMs = Interlocked.Read(ref audioBytes) / 192.0;
        Assert.True(Math.Abs(videoMs - audioMs) < 300, $"video {videoMs} ms, audio {audioMs} ms.");

        await bridge.StopAsync();
        await drain;
    }

    [Fact]
    public void Health_ToleratesMildOrBriefRepeats_WhileOutputKeepsRealTime()
    {
        var feed = new Feed();
        feed.Run(20, repeated: 0);
        feed.Run(240, repeated: 3); // 24 of 30 new frames/s for two minutes.
        feed.Run(14, repeated: 6); // A 7 s dip to 18/s.
        feed.Run(20, repeated: 0);
        Assert.Empty(feed.Monitor.Events);
    }

    [Fact]
    public void Health_WarnsOnSustainedRepeats_HoldsNearTheFloor_AndKeepsClickOnlyStepDown()
    {
        var feed = new Feed();
        feed.Run(20, repeated: 0);
        feed.Run(30, repeated: 6);
        var raised = Assert.Single(feed.Monitor.Events);
        Assert.Contains("trigger=fresh_fps", raised.Detail);

        feed.Run(30, repeated: 4); // 22/s: above the floor, below recovery.
        Assert.NotNull(feed.Monitor.ActiveWarning);
        feed.Run(20, repeated: 0);
        Assert.Null(feed.Monitor.ActiveWarning);

        feed.Run(30, repeated: 6);
        Assert.DoesNotContain(feed.Monitor.Events, e => e.Kind == StreamHealthKind.StepDownApplied);
        Assert.Equal(500, feed.Monitor.ApplyStepDown(600, StreamConfigValidator.MinBitrateKbps).NewBitrateKbps);
    }

    [Fact]
    public void Health_StillWarnsQuickly_ForSevereRepeatsOrSlowOutput()
    {
        var severe = new Feed();
        severe.Run(20, repeated: 0);
        severe.Run(10, repeated: 12);
        Assert.NotNull(severe.Monitor.ActiveWarning);
        severe.Run(30, repeated: 4);
        Assert.NotNull(severe.Monitor.ActiveWarning);
        severe.Run(20, repeated: 0);
        Assert.Null(severe.Monitor.ActiveWarning);

        var slow = new Feed();
        slow.Run(20, repeated: 0);
        slow.Run(10, repeated: 2, perSample: 8);
        Assert.Contains("speed", Assert.Single(slow.Monitor.Events).Detail);
    }

    [Fact]
    public void RemotePage_HidesSyncUntilMeasured()
    {
        var html = RemoteControlPage.RenderHtml(new RemoteControlPageModel("AB12CD", ["Screen"]));
        Assert.Contains("<p id=\"syncStatus\" class=\"muted\" hidden></p>", html);
        Assert.Contains("s[1] !== 'Not measured yet'", html);
    }

    private sealed class Feed
    {
        private long _frame;
        private TimeSpan _now;
        private PacedFrameCounts _paced;

        public Feed()
        {
            Monitor.UsePacedFrames(() => _paced);
            Monitor.TolerateRepeatedFrames();
        }

        public StreamHealthMonitor Monitor { get; } = new();

        public void Run(int samples, int repeated, int perSample = 15)
        {
            for (var i = 0; i < samples; i++)
            {
                _now += TimeSpan.FromMilliseconds(500);
                _frame += perSample;
                _paced = new PacedFrameCounts(_paced.Fresh + perSample - repeated, _paced.Repeated + repeated, 0);
                Monitor.Observe(
                    new FfmpegProgressSnapshot("continue", _frame, 30, _frame * 1_000_000 / 30, null, null, "1.00x",
                        new Dictionary<string, string> { ["drop_frames"] = "0" }),
                    _now);
            }
        }
    }

    private static CaptureSession NewSession()
    {
        var session = new CaptureSession(null, new ManualSource(), null);
        session.AudioPipeline.Start(1, 0);
        return session;
    }

    private static int Take(AudioMixPipeline audio, object owner)
    {
        var count = 0;
        while (audio.TryTake(owner, out var chunk))
        {
            chunk!.Dispose();
            count++;
        }

        return count;
    }

    private sealed class ManualSource : IAudioCaptureSource
    {
        public AudioEndpointInfo Endpoint { get; } = new("manual", "manual", AudioEndpointRole.Microphone, IsDefault: true);
        public int Generation => 1;
        public bool IsLost => false;
        public event Action? DeviceLost { add { } remove { } }
        public Task StartAsync(BoundedSampleQueue<AudioChunkSample> sink, PrivacyGate privacy, CopyAccounting copies, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StopAsync() => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
