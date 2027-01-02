using System.Diagnostics;
using System.Drawing;
using PulseCast.App.Services;
using Xunit;

namespace PulseCast.App.Tests;

public sealed class ReplaySpeedTests : IDisposable
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan Nominal = TimeSpan.FromSeconds(1.0 / 30);
    private static readonly byte[] Red = ReplayJpeg.SolidBgra(16, 16, 0, 0, 255);
    private static readonly byte[] Blue = ReplayJpeg.SolidBgra(16, 16, 255, 0, 0);
    private static readonly byte[] Large = ReplayJpeg.SolidBgra(640, 360, 32, 64, 96);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pulsecast-replay-" + Guid.NewGuid().ToString("N"));
    private readonly ManualResetEventSlim _first = new();
    private readonly ManualResetEventSlim _rest = new();
    private readonly ReplayBuffer _buffer;
    private readonly RecordingMuxer _muxer = new();
    private int _calls;
    private TimeSpan _now;

    public ReplaySpeedTests()
    {
        _buffer = new ReplayBuffer
        {
            SaveDirectoryOverride = _dir,
            MuxerOverride = _muxer,
            ClockForTests = () => _now,
            MaxEncodeWorkers = 2
        };
        _buffer.Enable(10);
    }

    public void Dispose()
    {
        _first.Set();
        _rest.Set();
        _buffer.Dispose();
        try { if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true); } catch { /* temp cleanup */ }
    }

    [Fact]
    public void RepeatedDrops_StartSecondWorker_AndFramesStayInOrder()
    {
        StartTwoWorkers();
        _rest.Set();
        // The later frame has finished, but must wait for the earlier one.
        Assert.False(_buffer.WaitForPendingEncodes(TimeSpan.FromMilliseconds(200)));
        Assert.Equal(0, _buffer.BufferedFrameCount);

        _first.Set();
        Assert.True(_buffer.WaitForPendingEncodes(Wait));
        Assert.Equal(2, _buffer.BufferedFrameCount);
        Assert.Equal(0.4 + Nominal.TotalSeconds, _buffer.BufferedDurationSeconds, 3);

        Assert.True(_buffer.TrySaveReplay(out _, out _));
        Assert.True(Center(_muxer.Frames[0]).R > 200);
        Assert.True(Center(_muxer.Frames[^1]).B > 200);
    }

    [Fact]
    public void Flush_DropsFramesFromBothWorkers()
    {
        StartTwoWorkers();
        _rest.Set();
        Assert.False(_buffer.WaitForPendingEncodes(TimeSpan.FromMilliseconds(200)));

        _buffer.Flush();
        _first.Set();
        Assert.True(_buffer.WaitForPendingEncodes(Wait));
        Assert.Equal(0, _buffer.BufferedFrameCount);
        Assert.False(_buffer.TrySaveReplay(out _, out _));

        Queue(Blue);
        // Saving waits only briefly for encoding, which a busy test run can exceed.
        Assert.True(_buffer.WaitForPendingEncodes(Wait));
        Assert.True(_buffer.TrySaveReplay(out _, out var error), error);
        Assert.All(_muxer.Frames, f => Assert.True(Center(f).B > 200 && Center(f).R < 50));
    }

    [Fact]
    public void Disable_DropsFramesFromBothWorkers()
    {
        StartTwoWorkers();
        _buffer.Disable();
        _buffer.Enable(10);
        _first.Set();
        _rest.Set();

        Assert.True(_buffer.WaitForPendingEncodes(Wait));
        Assert.Equal(0, _buffer.BufferedFrameCount);
        Assert.False(_buffer.SecondWorkerAllowed);
    }

    [Theory]
    [InlineData("h264_qsv", 1920, 1080, "h264_qsv")]
    [InlineData("h264_nvenc", 1080, 1920, "h264_nvenc")]
    [InlineData("h264_amf", 1280, 720, "h264_amf")]
    [InlineData("h264_mf", 1920, 1080, null)]
    [InlineData("libx264", 1920, 1080, null)]
    [InlineData(null, 1920, 1080, null)]
    [InlineData("h264_qsv", 64, 64, null)]
    public void HardwareEncoder_FollowsStreamChoice(string? stream, int width, int height, string? expected)
        => Assert.Equal(expected, FfmpegReplayMp4Muxer.ChooseHardwareEncoder(stream, [new ReplayJpegFrame([1], Nominal, width, height)]));

    [Fact]
    public void Save_UsesHardwareEncoderFirst()
    {
        var runs = SaveWithFakeFfmpeg(failHardware: false, out var ok);

        Assert.True(ok);
        var args = Assert.Single(runs);
        Assert.Contains("h264_qsv", args);
        Assert.Contains("nv12", args);
        Assert.DoesNotContain("-profile:v", args);
    }

    [Fact]
    public void Save_FallsBackToWindowsEncoder()
    {
        var runs = SaveWithFakeFfmpeg(failHardware: true, out var ok);

        Assert.True(ok);
        Assert.Equal(2, runs.Count);
        Assert.Contains("h264_qsv", runs[0]);
        Assert.Contains("h264_mf", runs[1]);
    }

    [Fact]
    public void FlushDuringHardwareSave_SkipsFallback()
    {
        var runs = 0;
        UseLargeFrame(args =>
        {
            runs++;
            _buffer.Flush();
            return "failed";
        });

        Assert.False(_buffer.TrySaveReplay("raced.mp4", out _, out var error));
        Assert.Equal(1, runs);
        Assert.Contains("cleared", error);
        Assert.False(File.Exists(Path.Combine(_dir, "raced.mp4")));
    }

    [RealH264MfFact]
    public void RealSave_WithMissingHardware_StillWritesMp4()
    {
        var jpeg = ReplayJpeg.EncodeBgra(Large, 640, 360);
        var frames = Enumerable.Repeat(new ReplayJpegFrame(jpeg, Nominal, 640, 360), 10).ToList();
        Directory.CreateDirectory(_dir);
        var muxer = new FfmpegReplayMp4Muxer(RealH264MfFactAttribute.FfmpegPath) { StreamEncoder = () => "h264_nvenc" };

        Assert.True(muxer.TryMux(frames, Path.Combine(_dir, "real.mp4"), out var error), error);
    }

    [RealH264MfFact]
    public void RealSave_StopsWhenCancelled()
    {
        var jpeg = ReplayJpeg.EncodeBgra(Large, 640, 360);
        var frames = Enumerable.Repeat(new ReplayJpegFrame(jpeg, Nominal, 640, 360), 900).ToList();
        Directory.CreateDirectory(_dir);
        var output = Path.Combine(_dir, "cancel.mp4");
        var checks = 0;
        var muxer = new FfmpegReplayMp4Muxer(RealH264MfFactAttribute.FfmpegPath);

        // One check per written frame and one before launch, so this lands while FFmpeg runs.
        Assert.False(muxer.TryMux(frames, output, () => ++checks > frames.Count + 1, out _));
        Assert.False(File.Exists(output));
    }

    [Fact]
    public void Save_RunsBelowNormalPriority()
        => Assert.Equal(ProcessPriorityClass.BelowNormal, FfmpegReplayMp4Muxer.SavePriority);

    [Fact]
    public void Encoder_KeepsGradientWhenDownscaling()
    {
        const int w = 1922, h = 1080;
        var frame = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var i = (y * w + x) * 4;
                frame[i] = (byte)(x * 255 / w);
                frame[i + 1] = (byte)(y * 255 / h);
                frame[i + 2] = 128;
                frame[i + 3] = 255;
            }
        }

        using var stream = new MemoryStream(ReplayJpeg.EncodeBgra(frame, w, h));
        using var image = new Bitmap(stream);
        var c = image.GetPixel(image.Width - 20, image.Height / 2);
        Assert.InRange(c.B, 240, 255);
        Assert.InRange(c.G, 118, 138);
        Assert.InRange(c.R, 118, 138);
    }

    private void StartTwoWorkers()
    {
        _buffer.BeforeEncodeForTests = () =>
        {
            var gate = Interlocked.Increment(ref _calls) == 1 ? _first : _rest;
            gate.Wait(Wait);
        };
        Queue(Red);
        Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref _calls) == 1, Wait));
        for (var i = 0; i < 3; i++)
        {
            _now += TimeSpan.FromMilliseconds(100);
            Queue(Red);
        }

        Assert.False(_buffer.SecondWorkerAllowed);
        _now += TimeSpan.FromMilliseconds(100);
        Queue(Blue);
        Assert.True(_buffer.SecondWorkerAllowed);
        Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref _calls) == 2, Wait));
    }

    private List<IReadOnlyList<string>> SaveWithFakeFfmpeg(bool failHardware, out bool ok)
    {
        var runs = new List<IReadOnlyList<string>>();
        UseLargeFrame(args =>
        {
            runs.Add(args);
            if (failHardware && args.Contains("h264_qsv"))
            {
                return "failed";
            }

            new StubReplayMp4Muxer().TryMux([], args[^1], out _);
            return null;
        });
        ok = _buffer.TrySaveReplay(out _, out _);
        return runs;
    }

    private void UseLargeFrame(Func<IReadOnlyList<string>, string?> run)
    {
        _buffer.MuxerOverride = new FfmpegReplayMp4Muxer { RunForTests = run, StreamEncoder = () => "h264_qsv" };
        _buffer.AdmitFrame(Large, 640, 360, TimeSpan.FromSeconds(1));
    }

    private void Queue(byte[] frame) => _buffer.QueueFrame(frame, 16, 16, Nominal, _buffer.Epoch);

    private static Color Center(ReplayJpegFrame frame)
    {
        using var stream = new MemoryStream(frame.Jpeg);
        using var image = new Bitmap(stream);
        return image.GetPixel(8, 8);
    }

    private sealed class RecordingMuxer : IReplayMp4Muxer
    {
        public IReadOnlyList<ReplayJpegFrame> Frames { get; private set; } = [];

        public bool TryMux(IReadOnlyList<ReplayJpegFrame> frames, string outputPath, out string? error)
        {
            Frames = frames;
            return new StubReplayMp4Muxer().TryMux(frames, outputPath, out error);
        }
    }
}
