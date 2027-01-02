using System.Drawing;
using PulseCast.App.Services;
using Xunit;

namespace PulseCast.App.Tests;

public sealed class ReplayBackgroundEncodingTests : IDisposable
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan Nominal = TimeSpan.FromSeconds(1.0 / 30);
    private static readonly byte[] Red = ReplayJpeg.SolidBgra(16, 16, 0, 0, 255);
    private static readonly byte[] Blue = ReplayJpeg.SolidBgra(16, 16, 255, 0, 0);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pulsecast-replay-" + Guid.NewGuid().ToString("N"));
    private readonly RecordingMuxer _muxer = new();
    private readonly ReplayBuffer _buffer;
    private TimeSpan _now;

    public ReplayBackgroundEncodingTests()
    {
        _buffer = new ReplayBuffer { SaveDirectoryOverride = _dir, MuxerOverride = _muxer, ClockForTests = () => _now };
        _buffer.Enable(10);
    }

    public void Dispose()
    {
        _buffer.Dispose();
        try { if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true); } catch { /* temp cleanup */ }
    }

    [Fact]
    public void Queue_ReturnsWhileEncoding_AndKeepsOnlyNewestWaitingFrame()
    {
        using var hold = new Hold(_buffer);
        Queue(Red);
        hold.WaitUntilHeld();
        _now += TimeSpan.FromSeconds(1);
        Queue(Red);
        _now += TimeSpan.FromSeconds(1);
        Queue(Blue);
        hold.Release();
        Drain();

        Assert.Equal(2, hold.Calls);
        Assert.Equal(2, _buffer.BufferedFrameCount);
        Assert.Equal(2 + Nominal.TotalSeconds, _buffer.BufferedDurationSeconds, 3);
    }

    [Fact]
    public void Queue_CopiesCallerBuffer()
    {
        using var hold = new Hold(_buffer);
        var shared = (byte[])Red.Clone();
        Queue(shared);
        Array.Clear(shared);
        hold.Release();
        Drain();

        Assert.True(_buffer.TrySaveReplay(out _, out _));
        Assert.True(Center(_muxer.Frames[0]).R > 200);
    }

    [Fact]
    public void Flush_DropsInFlightAndQueuedFrames()
    {
        using var hold = new Hold(_buffer);
        Queue(Red);
        hold.WaitUntilHeld();
        Queue(Red);
        _buffer.Flush();
        hold.Release();
        Drain();

        Assert.Equal(1, hold.Calls);
        Assert.Equal(0, _buffer.BufferedFrameCount);
        Assert.False(_buffer.TrySaveReplay(out _, out _));
    }

    [Fact]
    public void Flush_OnlyLaterFramesReachSavedReplay()
    {
        using var hold = new Hold(_buffer);
        Queue(Red);
        hold.WaitUntilHeld();
        _buffer.Flush();
        Queue(Blue);
        hold.Release();

        Assert.True(_buffer.TrySaveReplay(out _, out _));
        Assert.All(_muxer.Frames, f => Assert.True(Center(f).B > 200 && Center(f).R < 50));
    }

    [Fact]
    public void Queue_RejectsFrameReadBeforeFlush()
    {
        var epoch = _buffer.Epoch;
        _buffer.Flush();
        _buffer.QueueFrame(Red, 16, 16, Nominal, epoch);
        Drain();

        Assert.Equal(0, _buffer.BufferedFrameCount);
    }

    [Fact]
    public void DisableAndDispose_DropInFlightFrame()
    {
        using var hold = new Hold(_buffer);
        Queue(Red);
        hold.WaitUntilHeld();
        _buffer.Disable();
        _buffer.Enable(10);
        hold.Release();
        Drain();
        Assert.Equal(0, _buffer.BufferedFrameCount);

        using var second = new Hold(_buffer);
        Queue(Red);
        second.WaitUntilHeld();
        _buffer.Dispose();
        second.Release();
        Drain();
        Assert.Equal(0, _buffer.BufferedFrameCount);
    }

    [Fact]
    public void FlushDuringSave_DiscardsOutput()
    {
        Queue(Red);
        _muxer.DuringMux = _buffer.Flush;

        Assert.False(_buffer.TrySaveReplay("raced.mp4", out var path, out var error));
        Assert.Null(path);
        Assert.NotNull(error);
        Assert.Null(_buffer.LastSavedPath);
        Assert.False(File.Exists(Path.Combine(_dir, "raced.mp4")));
    }

    [Fact]
    public void Save_KeepsRealDurationOfEachFrame()
    {
        Queue(Red);
        Drain();
        _now += TimeSpan.FromSeconds(3);
        Queue(Blue);
        Drain();
        _now += TimeSpan.FromSeconds(1);

        Assert.True(_buffer.TrySaveReplay(out _, out _));
        Assert.Equal(4, _muxer.Frames.Sum(f => f.Duration.TotalSeconds), 3);
        Assert.Equal(120, _muxer.Frames.Count);
        Assert.True(Center(_muxer.Frames[89]).R > 200);
        Assert.True(Center(_muxer.Frames[90]).B > 200);
    }

    [Fact]
    public void PerSlotFrames_WithCatchUpGap_KeepRealTiming()
    {
        // Ten slots, a 500 ms stall that the pipe fills with repeats, then ten more slots.
        for (var i = 0; i < 10; i++)
        {
            Queue(Red);
            Drain();
            _now += Nominal;
        }

        _now += TimeSpan.FromMilliseconds(500);
        for (var i = 0; i < 10; i++)
        {
            Queue(Blue);
            Drain();
            _now += Nominal;
        }

        Assert.True(_buffer.TrySaveReplay(out _, out _));
        Assert.Equal(35, _muxer.Frames.Count);
        Assert.Equal(10, _muxer.Frames.Take(10).Select(f => f.Jpeg).Distinct().Count());
        Assert.All(_muxer.Frames.Skip(9).Take(16), f => Assert.Same(_muxer.Frames[9].Jpeg, f.Jpeg));
        Assert.NotSame(_muxer.Frames[9].Jpeg, _muxer.Frames[25].Jpeg);
        Assert.Equal(10, _muxer.Frames.Skip(25).Select(f => f.Jpeg).Distinct().Count());
    }

    [Fact]
    public void LongStaticFrame_IsCappedAtWindow()
    {
        Queue(Red);
        Drain();
        _now += TimeSpan.FromSeconds(60);

        Assert.True(_buffer.TrySaveReplay(out _, out _));
        Assert.Equal(10, _buffer.BufferedDurationSeconds, 3);
    }

    [Fact]
    public void Trim_KeepsUnexpiredPartOfLongFrame()
    {
        Queue(Red);
        Drain();
        _now += TimeSpan.FromSeconds(10);
        Queue(Blue);
        Drain();
        _now += TimeSpan.FromSeconds(2);

        Assert.True(_buffer.TrySaveReplay(out _, out _));
        Assert.Equal(10, _buffer.BufferedDurationSeconds, 3);
        Assert.Equal(300, _muxer.Frames.Count);
        Assert.True(Center(_muxer.Frames[239]).R > 200);
        Assert.True(Center(_muxer.Frames[240]).B > 200);
    }

    [Fact]
    public async Task StreamService_Stop_EndsTimeline()
    {
        await using var service = new StreamService();
        service.Replay.SaveDirectoryOverride = _dir;
        service.Replay.MuxerOverride = _muxer;
        service.Replay.ClockForTests = () => _now;
        service.Replay.Enable(10);
        service.AttachPreviewOutputs();
        service.Preview.Publish(Red, 16, 16);
        Assert.True(service.Replay.WaitForPendingEncodes(Wait));
        _now += TimeSpan.FromSeconds(2);

        await service.StopAsync();
        _now += TimeSpan.FromSeconds(100);

        Assert.True(service.Replay.TrySaveReplay(out _, out _));
        Assert.Equal(2, service.Replay.BufferedDurationSeconds, 3);
    }

    [Fact]
    public void EndTimeline_ExcludesIdleTime()
    {
        Queue(Red);
        Drain();
        _now += TimeSpan.FromSeconds(1);
        using var hold = new Hold(_buffer);
        Queue(Red);
        hold.WaitUntilHeld();
        _now += TimeSpan.FromSeconds(1);
        _buffer.EndTimeline();
        _now += TimeSpan.FromSeconds(100);
        hold.Release();
        Drain();
        Queue(Blue);
        Drain();

        Assert.Equal(2 + Nominal.TotalSeconds, _buffer.BufferedDurationSeconds, 3);
    }

    [Fact]
    public void Encoder_DownscalesAndKeepsOrientation()
    {
        const int w = 1920, h = 1080;
        var frame = ReplayJpeg.SolidBgra(w, h, 0, 0, 255);
        ReplayJpeg.SolidBgra(w, h / 2, 255, 0, 0).CopyTo(frame, w * (h / 2) * 4);
        using var encoder = new ReplayJpegEncoder();
        encoder.Encode(Red, 16, 16);

        for (var i = 0; i < 2; i++)
        {
            using var image = Decode(encoder.Encode(frame, w, h));
            Assert.Equal(1280, image.Width);
            Assert.Equal(720, image.Height);
            Assert.True(image.GetPixel(640, 100).R > 200);
            Assert.True(image.GetPixel(640, 600).B > 200);
        }
    }

    [Fact]
    public void StreamService_PrivacyOffDuringEncode_LeavesNothingToSave()
    {
        var service = new StreamService();
        service.Replay.SaveDirectoryOverride = _dir;
        service.Replay.MuxerOverride = _muxer;
        service.Replay.Enable(10);
        service.AttachPreviewOutputs();
        using var hold = new Hold(service.Replay);

        service.Preview.Publish(Red, 16, 16);
        hold.WaitUntilHeld();
        service.Preview.Publish(Red, 16, 16);
        service.PrivacyOff();
        service.Preview.ClearPrivacyCover();
        hold.Release();
        Assert.True(service.Replay.WaitForPendingEncodes(Wait));

        Assert.Equal(0, service.Replay.BufferedFrameCount);
        Assert.False(service.Replay.TrySaveReplay(out _, out _));

        service.Preview.Publish(Blue, 16, 16);
        Assert.True(service.Replay.TrySaveReplay(out _, out _));
        Assert.All(_muxer.Frames, f => Assert.True(Center(f).B > 200));
        service.Replay.Dispose();
    }

    private void Queue(byte[] frame) => _buffer.QueueFrame(frame, 16, 16, Nominal, _buffer.Epoch);

    private void Drain() => Assert.True(_buffer.WaitForPendingEncodes(Wait));

    private static Bitmap Decode(byte[] jpeg)
    {
        using var stream = new MemoryStream(jpeg);
        using var image = new Bitmap(stream);
        return new Bitmap(image);
    }

    private static Color Center(ReplayJpegFrame frame)
    {
        using var image = Decode(frame.Jpeg);
        return image.GetPixel(8, 8);
    }

    private sealed class Hold : IDisposable
    {
        private readonly ManualResetEventSlim _held = new();
        private readonly ManualResetEventSlim _release = new();
        private int _calls;

        public Hold(ReplayBuffer buffer)
        {
            buffer.BeforeEncodeForTests = () =>
            {
                Interlocked.Increment(ref _calls);
                _held.Set();
                _release.Wait(Wait);
            };
        }

        public int Calls => Volatile.Read(ref _calls);

        public void WaitUntilHeld() => Assert.True(_held.Wait(Wait));

        public void Release() => _release.Set();

        public void Dispose() => _release.Set();
    }

    private sealed class RecordingMuxer : IReplayMp4Muxer
    {
        public IReadOnlyList<ReplayJpegFrame> Frames { get; private set; } = [];

        public Action? DuringMux { get; set; }

        public bool TryMux(IReadOnlyList<ReplayJpegFrame> frames, string outputPath, out string? error)
        {
            Frames = frames;
            DuringMux?.Invoke();
            return new StubReplayMp4Muxer().TryMux(frames, outputPath, out error);
        }
    }
}
