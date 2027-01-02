using System.Diagnostics;
using System.Text.Json;
using PulseCast.App.Capture;
using PulseCast.App.Services;
using PulseCast.App.Tests.Fakes;
using PulseCast.App.Validation;
using Xunit;

namespace PulseCast.App.Tests;

public class EngineTimingTests
{
    // Large enough that a write blocks until the client reads.
    private const int Size = 128;

    [Fact]
    public async Task Stall_IsFilledWithPreviousFrame_SoNewFrameKeepsItsTime()
    {
        await using var session = new CaptureSession(null, null, null);
        await using var bridge = new CapturePipeBridge(session, Size, Size, frameRate: 10);
        // A scheduling delay in this reader would otherwise look like a slow encoder and
        // end the burst early. CaptureFramePacerTests covers that cutoff on a simulated clock.
        bridge.IgnoreSlowCatchUpWrites();
        bridge.BeginAccept();
        using var client = PipeTestIo.Connect(bridge.VideoPipePath);
        session.VideoQueue.TryEnqueue(Sample(10));
        Assert.Equal(10, await ReadAsync(client));

        await Task.Delay(800); // Eight 100 ms slots.
        session.VideoQueue.TryEnqueue(Sample(20));
        var repeats = 0;
        while (await ReadAsync(client) == 10)
        {
            Assert.True(++repeats < 200);
        }

        Assert.True(repeats >= 6, $"Only {repeats} repeated frames.");
        Assert.True(bridge.Compositor.Telemetry.RepeatedFrames >= 5);
        Assert.True(bridge.Compositor.Telemetry.FreshFrames >= 1);
    }

    [Fact]
    public async Task SlowReader_StillGetsMostlyNewFrames()
    {
        await using var session = new CaptureSession(null, null, null);
        await using var bridge = new CapturePipeBridge(session, Size, Size, frameRate: 50);
        bridge.BeginAccept();
        using var client = PipeTestIo.Connect(bridge.VideoPipePath);
        session.VideoQueue.TryEnqueue(Sample(10));

        var telemetry = bridge.Compositor.Telemetry;
        var seen = new HashSet<byte>();
        for (var i = 0; i < 60; i++)
        {
            seen.Add(await ReadAsync(client));
            session.VideoQueue.TryEnqueue(Sample((byte)(11 + i)));
            await Task.Delay(i == 5 ? 300 : 30); // One stall, then slower than the 20 ms period.
        }

        Assert.True(seen.Count > 30, $"Only {seen.Count} distinct frames.");
        Assert.True(
            telemetry.FreshFrames > telemetry.RepeatedFrames,
            $"fresh={telemetry.FreshFrames} repeated={telemetry.RepeatedFrames}");
    }

    [Fact]
    public async Task PrivacyDuringCatchUp_StopsRepeatingOldFrame()
    {
        await using var session = new CaptureSession(null, null, null);
        await using var bridge = new CapturePipeBridge(session, Size, Size, frameRate: 20);
        bridge.BeginAccept();
        using var client = PipeTestIo.Connect(bridge.VideoPipePath);
        session.VideoQueue.TryEnqueue(Sample(10));
        Assert.Equal(10, await ReadAsync(client));

        await Task.Delay(600);
        Assert.Equal(10, await ReadAsync(client));
        Assert.Equal(10, await ReadAsync(client));

        await AssertOnlyInFlightFrameSurvivesAsync(session, bridge, client, framesRead: 3);
    }

    [Fact]
    public async Task QuickPrivacyToggle_DoesNotReuseHeldFrame()
    {
        await using var session = new CaptureSession(null, null, null);
        var layers = new PreviewLayerGraph();
        var cam = layers.AddFromCatalog(PreviewLayerKind.CameraStub);
        layers.SetGeometry(cam.Id, 0.5f, 0.5f, 0.5f, 0.5f);
        await using var bridge = new CapturePipeBridge(session, Size, Size, frameRate: 10, layers: layers);
        bridge.BeginAccept();
        using var client = PipeTestIo.Connect(bridge.VideoPipePath);
        session.VideoQueue.TryEnqueue(Sample(10));
        Assert.Equal(10, await ReadAsync(client));

        await AssertOnlyInFlightFrameSurvivesAsync(session, bridge, client, framesRead: 1);
    }

    [Fact]
    public async Task PrivacyOff_StartsNoFurtherWrites()
    {
        await using var session = new CaptureSession(null, null, null);
        await using var bridge = new CapturePipeBridge(session, Size, Size, frameRate: 20);
        bridge.BeginAccept();
        using var client = PipeTestIo.Connect(bridge.VideoPipePath);
        session.VideoQueue.TryEnqueue(Sample(10));
        Assert.Equal(10, await ReadAsync(client));

        await Task.Delay(300);
        var started = CutPrivacy(session, bridge);
        Assert.InRange(started - 1, 0, 1);
        if (started == 2)
        {
            Assert.Equal(10, await ReadAsync(client));
        }

        session.VideoQueue.TryEnqueue(Sample(11));
        await Task.Delay(300);
        Assert.Equal(started, bridge.VideoWritesStarted);
    }

    private static long CutPrivacy(CaptureSession session, CapturePipeBridge bridge)
    {
        lock (session.Privacy.TransitionLock)
        {
            session.Privacy.PrivacyOff(session.VideoQueue);
            return bridge.VideoWritesStarted;
        }
    }

    private static async Task AssertOnlyInFlightFrameSurvivesAsync(
        CaptureSession session, CapturePipeBridge bridge, Stream client, int framesRead)
    {
        var inFlight = CutPrivacy(session, bridge) - framesRead;
        Assert.InRange(inFlight, 0, 1);
        session.Privacy.EnableCapture();
        session.VideoQueue.TryEnqueue(Sample(99));

        if (inFlight == 1)
        {
            Assert.Equal(10, await ReadAsync(client));
        }

        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(99, await ReadAsync(client));
        }
    }

    [Fact]
    public async Task StaticScreen_StillUpdatesCamera_AndRestoresBaseWhenHidden()
    {
        await using var session = new CaptureSession(null, null, null);
        var preview = new PreviewFrameSlot();
        var layers = new PreviewLayerGraph();
        var cam = layers.AddFromCatalog(PreviewLayerKind.CameraStub);
        layers.SetGeometry(cam.Id, 0f, 0f, 1f, 1f);
        cam.SetSolidSource(8, 8, 50, 50, 50);
        await using var bridge = new CapturePipeBridge(session, Size, Size, frameRate: 30, preview: preview, layers: layers);
        bridge.BeginAccept();
        using var client = PipeTestIo.Connect(bridge.VideoPipePath);
        session.VideoQueue.TryEnqueue(Sample(10));

        await ReadUntilAsync(client, 50);
        cam.SetSolidSource(8, 8, 80, 80, 80);
        await ReadUntilAsync(client, 80);
        Assert.True(preview.TryGetLatest(out var shown, out _, out _));
        Assert.Equal(80, shown[0]);

        layers.SetVisible(cam.Id, false);
        await ReadUntilAsync(client, 10);
        Assert.True(preview.TryGetLatest(out shown, out _, out _));
        Assert.Equal(10, shown[0]);
        Assert.Equal(1, bridge.Compositor.Telemetry.ComposeSamples);
    }

    [Fact]
    public async Task StaticScreen_StillRecomposesVerticalCanvas()
    {
        await using var session = new CaptureSession(null, null, null);
        var vertical = new VerticalCanvas(36, 64) { Enabled = true };
        await using var bridge = new CapturePipeBridge(
            session, Size, Size, frameRate: 30, layers: new PreviewLayerGraph(), verticalCanvas: vertical);
        bridge.BeginAccept();
        using var client = PipeTestIo.Connect(bridge.VideoPipePath);
        session.VideoQueue.TryEnqueue(Sample(10));

        var clock = Stopwatch.StartNew();
        while (bridge.Compositor.Telemetry.VerticalCanvasFrames < 3)
        {
            Assert.True(clock.Elapsed < PipeTestIo.DefaultReadTimeout);
            await ReadAsync(client);
        }
    }

    [Fact]
    public void RollingWindow_IgnoresStaleCumulativeAverage()
    {
        var feed = new Feed(new StreamHealthMonitor());
        feed.Run(30, fps: 30, cumulativeFps: 20, cumulativeSpeed: "0.70x");
        Assert.Empty(feed.Monitor.Events);
    }

    [Fact]
    public void RollingWindow_CatchesLateOverload_AndRecovers()
    {
        var feed = new Feed(new StreamHealthMonitor());
        feed.Run(20, fps: 30);
        feed.Run(10, fps: 15);
        Assert.Equal(StreamHealthKind.EncoderOverload, feed.Monitor.ActiveWarning?.Kind);

        feed.Run(12, fps: 30);
        Assert.Null(feed.Monitor.ActiveWarning);
    }

    [Fact]
    public void RepeatedFrames_AreScoredAsOverload_AndRecordedInDiagnostics()
    {
        var telemetry = new PipelineTelemetry();
        var feed = new Feed(new StreamHealthMonitor());
        feed.Monitor.UsePacedFrames(() => feed.Paced);

        feed.Run(20, fps: 30);
        Assert.Empty(feed.Monitor.Events);

        // FFmpeg still sees 30 fps, but a third of new frames are repeats. The warning fires on the fifth slow sample.
        feed.Run(10, fps: 30, repeatedPerSample: 5);
        var raised = Assert.Single(feed.Monitor.Events);
        Assert.Equal(StreamHealthKind.EncoderOverload, raised.Kind);
        Assert.Contains("trigger=fps", raised.Detail);
        Assert.Contains("fps=21.7 ", raised.Detail);
        Assert.Contains("repeated=25", raised.Detail);
        Assert.Contains("window=3s", raised.Detail);

        telemetry.RecordHealthEvent(raised.Detail);
        telemetry.RecordCompose(TimeSpan.FromMilliseconds(1), 1);
        telemetry.RecordRepeatedFrame();
        telemetry.RecordHealthEvent("rtmp://example.test/live/dummy");
        var path = Path.Combine(Path.GetTempPath(), $"pc-{Guid.NewGuid():N}.json");
        try
        {
            telemetry.WriteSessionReport(new CopyAccounting(), path);
            using var json = JsonDocument.Parse(File.ReadAllText(path));
            Assert.Equal(1, json.RootElement.GetProperty("v_repeat").GetInt64());
            var events = json.RootElement.GetProperty("health_events");
            Assert.Contains("repeated=25", events[0].GetString());
            Assert.DoesNotContain("dummy", events[1].GetString());
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void RollingOverload_KeepsClickOnlyStepDownAndFloor()
    {
        var feed = new Feed(new StreamHealthMonitor());
        feed.Monitor.UsePacedFrames(() => feed.Paced);
        feed.Run(30, fps: 30, repeatedPerSample: 10);

        Assert.NotNull(feed.Monitor.ActiveWarning);
        Assert.DoesNotContain(feed.Monitor.Events, e => e.Kind == StreamHealthKind.StepDownApplied);
        Assert.Equal(500, StreamConfigValidator.MinBitrateKbps);
        Assert.Equal(500, feed.Monitor.ApplyStepDown(600, StreamConfigValidator.MinBitrateKbps).NewBitrateKbps);
    }

    [Fact]
    public void RestartedCounters_DoNotLookLikeOverload()
    {
        var feed = new Feed(new StreamHealthMonitor());
        feed.Run(20, fps: 30);
        var restarted = new Feed(feed.Monitor) { Now = feed.Now };
        restarted.Run(10, fps: 30);
        Assert.Empty(feed.Monitor.Events);
    }

    private sealed class Feed(StreamHealthMonitor monitor)
    {
        private long _frame;
        public StreamHealthMonitor Monitor { get; } = monitor;
        public TimeSpan Now { get; set; }
        public PacedFrameCounts Paced { get; private set; }

        public void Run(int samples, double fps, string cumulativeSpeed = "1.00x", double cumulativeFps = 30, int repeatedPerSample = 0)
        {
            var perSample = (long)(fps / 2);
            for (var i = 0; i < samples; i++)
            {
                Now += TimeSpan.FromMilliseconds(500);
                _frame += perSample;
                Paced = new PacedFrameCounts(Paced.Fresh + perSample - repeatedPerSample, Paced.Repeated + repeatedPerSample, 0);
                var raw = new Dictionary<string, string> { ["drop_frames"] = "0" };
                Monitor.Observe(
                    new FfmpegProgressSnapshot("continue", _frame, cumulativeFps, _frame * 1_000_000 / 30, null, null, cumulativeSpeed, raw),
                    Now);
            }
        }
    }

    private static VideoFrameSample Sample(byte value) => new(Size, Size, 0, 0, SyntheticFrames.Solid(Size, Size, value, 0, 0));

    private static async Task<byte> ReadAsync(Stream client)
    {
        var buffer = new byte[Size * Size * 4];
        Assert.Equal(buffer.Length, await PipeTestIo.ReadExactAsync(client, buffer, PipeTestIo.DefaultReadTimeout));
        return buffer[0];
    }

    private static async Task ReadUntilAsync(Stream client, byte value)
    {
        var clock = Stopwatch.StartNew();
        while (await ReadAsync(client) != value)
        {
            Assert.True(clock.Elapsed < PipeTestIo.DefaultReadTimeout, $"Frame {value} never arrived.");
        }
    }
}
