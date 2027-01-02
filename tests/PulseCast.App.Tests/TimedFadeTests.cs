using System.Diagnostics;
using PulseCast.App.Capture;
using PulseCast.App.Services;
using PulseCast.App.Tests.Fakes;
using Xunit;

namespace PulseCast.App.Tests;

public class TimedFadeTests
{
    // Large enough that a write blocks until the client reads.
    private const int Size = 128;
    private long _nowMs;
    private readonly PreviewLayerGraph _layers = new();
    private readonly PreviewFrameSlot _preview = new();
    private readonly PreviewFrameSlot _verticalPreview = new();

    public TimedFadeTests()
    {
        _layers.Fade.Clock = () => TimeSpan.FromMilliseconds(Interlocked.Read(ref _nowMs));
        _layers.Fade.Duration = TimeSpan.FromMilliseconds(1000);
    }

    [Fact]
    public void DefaultLength_IsHalfASecond() =>
        Assert.Equal(TimeSpan.FromMilliseconds(500), new TimedFade().Duration);

    [Theory]
    [InlineData(12)] // Scalar tail only.
    [InlineData(4100)] // Vector path plus tail.
    public void Crossfade_BlendsThenReturnsTarget(int length)
    {
        var from = Enumerable.Repeat((byte)200, length).ToArray();
        var to = Enumerable.Repeat((byte)100, length).ToArray();
        var fade = new FrameCrossfade();
        fade.Start(from);
        Array.Clear(from); // The snapshot is a copy.

        Assert.All(fade.Apply(to, 0), b => Assert.Equal(200, b));
        Assert.All(fade.Apply(to, 0.5), b => Assert.Equal(150, b));
        Assert.Same(to, fade.Apply(to, 1));
        Assert.False(fade.IsActive);
    }

    [Fact]
    public void Crossfade_DifferentSize_Cuts()
    {
        var fade = new FrameCrossfade();
        fade.Start(new byte[8]);
        var to = new byte[16];
        Assert.Same(to, fade.Apply(to, 0.5));
    }

    [Fact]
    public void Hold_NeverOutlastsFadeLength()
    {
        var request = _layers.Fade.Begin();
        Assert.Equal(0, request.Progress(TimeSpan.FromMilliseconds(500)));
        Assert.Equal(1, request.Progress(TimeSpan.FromMilliseconds(1000)));

        Interlocked.Exchange(ref _nowMs, 1000);
        _layers.Fade.Release(request);
        Assert.Equal(1, request.Progress(TimeSpan.FromMilliseconds(1100)));
    }

    [Fact]
    public async Task PreviewPump_FadesBeforeGoingLive()
    {
        await using var session = new CaptureSession(null, null, null);
        await using var bridge = new CapturePipeBridge(session, Size, Size, preview: _preview, layers: _layers);
        bridge.BeginPreview(30);
        session.VideoQueue.TryEnqueue(Sample(200));
        await WaitForPreviewAsync(200);

        var request = _layers.Fade.Begin();
        session.VideoQueue.TryEnqueue(Sample(100));
        _layers.Fade.Release(request);
        Interlocked.Exchange(ref _nowMs, 500);
        await WaitForPreviewAsync(150);

        session.Privacy.PrivacyOff(session.VideoQueue);
        var clock = Stopwatch.StartNew();
        while (!_preview.IsPrivacyCoverVisible)
        {
            Assert.True(clock.Elapsed < PipeTestIo.DefaultReadTimeout, "Preview was not covered.");
            await Task.Delay(10);
        }
    }

    private async Task WaitForPreviewAsync(byte value)
    {
        var clock = Stopwatch.StartNew();
        while (!_preview.TryGetLatest(out var bgra, out _, out _) || bgra[0] != value)
        {
            Assert.True(clock.Elapsed < PipeTestIo.DefaultReadTimeout, $"Preview {value} never arrived.");
            await Task.Delay(10);
        }
    }

    [Fact]
    public void Studio_FadesOnlyForFade_AndCancelsOnCutDisableAndPrivacy()
    {
        using var studio = new StudioMode { Fade = _layers.Fade };
        studio.Enable();

        Take(studio, StudioTransition.Cut);
        Assert.Null(_layers.Fade.Current);

        Take(studio, StudioTransition.Fade);
        Assert.NotNull(_layers.Fade.Current);
        Take(studio, StudioTransition.Cut);
        Assert.Null(_layers.Fade.Current);

        Take(studio, StudioTransition.Fade);
        studio.Disable();
        Assert.Null(_layers.Fade.Current);

        studio.Enable();
        studio.StagePreview("look");
        studio.Take(out _);
        studio.ApplyTaken(() => studio.SetPrivacyCover(true));
        Assert.Null(_layers.Fade.Current);

        Take(studio, StudioTransition.Fade);
        Assert.Null(_layers.Fade.Current);
    }

    [Fact]
    public async Task Pump_FadesBothCanvasesAndPreview_OnStaticScreen()
    {
        await using var session = new CaptureSession(null, null, null);
        await using var bridge = Start(session);
        using var client = PipeTestIo.Connect(bridge.VideoPipePath);
        session.VideoQueue.TryEnqueue(Sample(200));
        Assert.Equal(200, await ReadAsync(client));

        var request = _layers.Fade.Begin();
        session.VideoQueue.TryEnqueue(Sample(100));
        for (var i = 0; i < 4; i++)
        {
            Assert.Equal(200, await ReadAsync(client)); // Held until the layout is applied.
        }

        _layers.Fade.Release(request);
        Interlocked.Exchange(ref _nowMs, 500);
        await ReadUntilAsync(client, 150);
        Assert.Equal(150, Shown(_preview));
        Assert.Equal(150, Shown(_verticalPreview));

        Interlocked.Exchange(ref _nowMs, 1000);
        await ReadUntilAsync(client, 100);
        Assert.Equal(100, Shown(_preview));
        Assert.Equal(100, Shown(_verticalPreview));
    }

    [Fact]
    public async Task Pump_CancelledFade_SwitchesAtOnce()
    {
        await using var session = new CaptureSession(null, null, null);
        await using var bridge = Start(session);
        using var client = PipeTestIo.Connect(bridge.VideoPipePath);
        await StartHalfwayFadeAsync(session, client);

        _layers.Fade.Cancel();
        await ReadUntilAsync(client, 100);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Pump_PrivacyMidFade_IsImmediate_AndNeverResumesOldFrames(bool quickToggle)
    {
        await using var session = new CaptureSession(null, null, null);
        await using var bridge = Start(session);
        using var client = PipeTestIo.Connect(bridge.VideoPipePath);
        var read = await StartHalfwayFadeAsync(session, client);

        long started;
        lock (session.Privacy.TransitionLock)
        {
            session.Privacy.PrivacyOff(session.VideoQueue);
            started = bridge.VideoWritesStarted;
        }

        var inFlight = started - read;
        Assert.InRange(inFlight, 0, 1);
        if (inFlight == 1)
        {
            Assert.Equal(150, await ReadAsync(client));
        }

        if (!quickToggle)
        {
            var clock = Stopwatch.StartNew();
            while (!_preview.IsPrivacyCoverVisible || !_verticalPreview.IsPrivacyCoverVisible)
            {
                Assert.True(clock.Elapsed < PipeTestIo.DefaultReadTimeout, "Preview was not covered.");
                await Task.Delay(10);
            }

            await Task.Delay(200);
            Assert.Equal(started, bridge.VideoWritesStarted);
        }

        // The request is left in place and the clock is frozen, so only the pump's own guard applies.
        session.Privacy.EnableCapture();
        _preview.ClearPrivacyCover();
        _verticalPreview.ClearPrivacyCover();
        session.VideoQueue.TryEnqueue(Sample(40));

        for (var i = 0; i < 4; i++)
        {
            Assert.Equal(40, await ReadAsync(client));
        }

        Assert.Equal(40, Shown(_preview));
        Assert.Equal(40, Shown(_verticalPreview));
    }

    [Fact]
    public async Task FadeTake_WaitsForFrameBeingPainted_ButPrivacyDoesNot()
    {
        using var studio = new StudioMode { Fade = _layers.Fade };
        studio.Enable();
        studio.Transition = StudioTransition.Fade;
        studio.StagePreview("look");
        Assert.True(studio.Take(out _));
        var applied = false;
        Task take;

        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var painter = Task.Run(() =>
        {
            lock (_layers.Fade.ComposeGate)
            {
                entered.Set();
                release.Wait(PipeTestIo.DefaultReadTimeout);
            }
        });
        entered.Wait(PipeTestIo.DefaultReadTimeout);
        try
        {
            take = Task.Run(() => studio.ApplyTaken(() => applied = true));
            await Task.Delay(100);
            Assert.False(take.IsCompleted);

            await Task.Run(() => studio.SetPrivacyCover(true)).WaitAsync(TimeSpan.FromSeconds(2));
        }
        finally
        {
            release.Set();
            await painter;
        }

        await take.WaitAsync(PipeTestIo.DefaultReadTimeout);
        Assert.True(applied);
        Assert.Null(_layers.Fade.Current);
    }

    private async Task<int> StartHalfwayFadeAsync(CaptureSession session, Stream client)
    {
        session.VideoQueue.TryEnqueue(Sample(200));
        Assert.Equal(200, await ReadAsync(client));
        var request = _layers.Fade.Begin();
        session.VideoQueue.TryEnqueue(Sample(100));
        _layers.Fade.Release(request);
        Interlocked.Exchange(ref _nowMs, 500);
        return 1 + await ReadUntilAsync(client, 150);
    }

    private CapturePipeBridge Start(CaptureSession session)
    {
        var bridge = new CapturePipeBridge(
            session, Size, Size, frameRate: 30, preview: _preview, layers: _layers,
            verticalCanvas: new VerticalCanvas(36, 64) { Enabled = true }, verticalPreview: _verticalPreview);
        bridge.BeginAccept();
        return bridge;
    }

    private static void Take(StudioMode studio, StudioTransition transition)
    {
        studio.Transition = transition;
        studio.StagePreview("look");
        Assert.True(studio.Take(out _));
        studio.ApplyTaken(() => { });
    }

    private static byte Shown(PreviewFrameSlot slot)
    {
        Assert.True(slot.TryGetLatest(out var bgra, out _, out _));
        return bgra[0];
    }

    private static VideoFrameSample Sample(byte value) =>
        new(Size, Size, 0, 0, SyntheticFrames.Solid(Size, Size, value, value, value));

    private static async Task<byte> ReadAsync(Stream client)
    {
        var buffer = new byte[Size * Size * 4];
        Assert.Equal(buffer.Length, await PipeTestIo.ReadExactAsync(client, buffer, PipeTestIo.DefaultReadTimeout));
        return buffer[0];
    }

    private static async Task<int> ReadUntilAsync(Stream client, byte value)
    {
        var clock = Stopwatch.StartNew();
        var read = 1;
        while (await ReadAsync(client) != value)
        {
            read++;
            Assert.True(clock.Elapsed < PipeTestIo.DefaultReadTimeout, $"Frame {value} never arrived.");
        }

        return read;
    }
}
