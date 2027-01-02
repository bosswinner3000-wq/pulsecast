using PulseCast.App.Services;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Milestone 5.3: Replay buffer — off until enabled.</summary>
public class ReplayBufferTests
{
    [Fact]
    public void Defaults_Off_UntilEnabled()
    {
        using var buffer = new ReplayBuffer();
        Assert.False(buffer.IsEnabled);
        Assert.False(ReplayBuffer.IsEnabledByDefault);
        Assert.Equal(ReplayBuffer.DefaultSeconds, buffer.Seconds);
        Assert.Equal(0, buffer.BufferedSeconds);
        Assert.False(buffer.TrySaveReplay(out var path, out var error));
        Assert.Null(path);
        Assert.Contains("off", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Enable_AllowsSave_WhenBufferHasContent()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pulsecast-replay-" + Guid.NewGuid().ToString("N"));
        using var buffer = CreateSaveableBuffer(dir);
        buffer.Enable(30);
        Assert.True(buffer.IsEnabled);
        Assert.Equal(30, buffer.Seconds);

        buffer.AdmitSyntheticSeconds(12);
        Assert.Equal(12, buffer.BufferedSeconds);
        Assert.True(buffer.BufferedBytes > 0);

        Assert.True(buffer.TrySaveReplay(out var path, out var error));
        Assert.Null(error);
        Assert.False(string.IsNullOrWhiteSpace(path));
        Assert.EndsWith(".mp4", path!, StringComparison.OrdinalIgnoreCase);
        Assert.True(File.Exists(path));
        Assert.True(FfmpegReplayMp4Muxer.LooksLikeMp4(path!));
        try { Directory.Delete(dir, recursive: true); } catch { /* temp cleanup */ }
    }

    [Fact]
    public void Disable_ClearsBuffer_AndBlocksSave()
    {
        using var buffer = new ReplayBuffer();
        buffer.Enable(20);
        buffer.AdmitSyntheticSeconds(8);
        buffer.Disable();

        Assert.False(buffer.IsEnabled);
        Assert.Equal(0, buffer.BufferedSeconds);
        Assert.Equal(0, buffer.BufferedBytes);
        Assert.False(buffer.TrySaveReplay(out _, out var error));
        Assert.Contains("off", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void CircularWindow_CapsAtConfiguredSeconds()
    {
        using var buffer = new ReplayBuffer();
        buffer.Enable(10);
        buffer.AdmitSyntheticSeconds(25);
        Assert.Equal(10, buffer.BufferedSeconds);
        Assert.True(buffer.BufferedBytes <= ReplayBuffer.MaxBufferedBytes);
    }

    [Fact]
    public void ThirtyFpsFrames_TrackActualDuration_NotOneSecondPerFrame()
    {
        using var buffer = new ReplayBuffer();
        buffer.Enable(5);
        var frame = ReplayJpeg.SolidBgra(32, 32, 10, 20, 30);
        var step = TimeSpan.FromSeconds(1.0 / 30.0);
        for (var i = 0; i < 90; i++)
        {
            buffer.AdmitFrame(frame, 32, 32, step);
        }

        Assert.InRange(buffer.BufferedDurationSeconds, 2.9, 3.1);
        Assert.True(buffer.BufferedFrameCount <= 90);
        Assert.True(buffer.BufferedBytes < 32 * 32 * 4 * 90);
    }

    [Fact]
    public void Flush_AndDispose_ClearBufferedBytes()
    {
        var buffer = new ReplayBuffer();
        buffer.Enable(15);
        buffer.AdmitSyntheticSeconds(6);
        Assert.True(buffer.BufferedBytes > 0);

        buffer.Flush();
        Assert.Equal(0, buffer.BufferedSeconds);
        Assert.Equal(0, buffer.BufferedBytes);
        Assert.True(buffer.IsEnabled);

        buffer.AdmitSyntheticSeconds(3);
        buffer.Dispose();
        Assert.False(buffer.IsEnabled);
        Assert.Equal(0, buffer.BufferedBytes);
        Assert.False(buffer.TrySaveReplay(out _, out var error));
        Assert.Contains("disposed", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SavePath_RejectsTraversalReservedNames_AndAllowsDoubleDotInFilename()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pulsecast-replay-" + Guid.NewGuid().ToString("N"));
        using var buffer = CreateSaveableBuffer(dir);
        buffer.Enable(10);
        buffer.AdmitSyntheticSeconds(2);

        Assert.False(buffer.TryResolveSavePath("../escape.mp4", out _, out var traversalError));
        Assert.Contains("parent-directory", traversalError, StringComparison.OrdinalIgnoreCase);

        Assert.False(buffer.TryResolveSavePath("CON.mp4", out _, out var reservedError));
        Assert.Contains("reserved", reservedError, StringComparison.OrdinalIgnoreCase);
        Assert.False(buffer.TryResolveSavePath("nul", out _, out _));
        Assert.False(buffer.TryResolveSavePath("COM1.mp4", out _, out _));
        Assert.False(buffer.TryResolveSavePath("LPT9.wav", out _, out _));

        Assert.True(buffer.TryResolveSavePath("my..clip.mp4", out var dotted, out var dottedError));
        Assert.Null(dottedError);
        Assert.EndsWith("my..clip.mp4", dotted, StringComparison.OrdinalIgnoreCase);

        Assert.False(buffer.TryResolveSavePath("bad|name.mp4", out _, out var invalidError));
        Assert.False(string.IsNullOrWhiteSpace(invalidError));

        Assert.True(buffer.TryResolveSavePath("safe-replay.mp4", out var ok, out var okError));
        Assert.Null(okError);
        Assert.StartsWith(Path.GetFullPath(dir), ok, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void DefaultSaveNames_AreUniqueWithinTheSameSecond()
    {
        var first = ReplayBuffer.UniqueReplayFileName();
        var second = ReplayBuffer.UniqueReplayFileName();
        Assert.NotEqual(first, second);
        Assert.EndsWith(".mp4", first, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("-", first, StringComparison.Ordinal);
    }

    [Fact]
    public void FailedMux_DoesNotLeaveGarbageMp4()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pulsecast-replay-" + Guid.NewGuid().ToString("N"));
        using var buffer = CreateSaveableBuffer(dir);
        buffer.MuxerOverride = new StubReplayMp4Muxer { Fail = true };
        buffer.Enable(10);
        buffer.AdmitSyntheticSeconds(2);

        Assert.False(buffer.TrySaveReplay("failed.mp4", out var path, out var error));
        Assert.Null(path);
        Assert.Contains("MP4", error, StringComparison.OrdinalIgnoreCase);
        Assert.False(File.Exists(Path.Combine(dir, "failed.mp4")));
        try { Directory.Delete(dir, recursive: true); } catch { /* temp cleanup */ }
    }

    [Fact]
    public void FfmpegMuxer_BuildsPlayableMp4Arguments()
    {
        var args = FfmpegReplayMp4Muxer.BuildArgumentList(@"C:\tmp\frame_%05d.jpg", 30, @"C:\tmp\out.mp4");
        Assert.Contains("-f", args);
        Assert.Contains("image2", args);
        Assert.Contains("h264_mf", args);
        Assert.Contains("yuv420p", args);
        Assert.Contains("+faststart", args);
        Assert.Contains("-b:v", args);
        Assert.Contains("120", FfmpegReplayMp4Muxer.BuildArgumentList("f", 300, "o"));
    }

    [Fact]
    public void FfmpegMuxer_MissingMediaFoundation_ExplainsMediaFeaturePack()
    {
        Assert.Contains("Media Feature Pack", FfmpegReplayMp4Muxer.DescribeFailure("[h264_mf] could not find any MFT for the given media type"));
        Assert.Contains("Media Feature Pack", FfmpegReplayMp4Muxer.DescribeFailure("[h264_mf] DLL mfplat.dll failed to open"));
        Assert.Contains("Media Feature Pack", FfmpegReplayMp4Muxer.DescribeFailure("[h264_mf] could not initialize MediaFoundation"));
        Assert.DoesNotContain("Media Feature Pack", FfmpegReplayMp4Muxer.DescribeFailure("disk full"));
    }

    [RealH264MfFact]
    public void FfmpegMuxer_RealH264Mf_WritesMp4ForTinyFrames() => AssertRealMux(16, 16);

    [RealH264MfFact]
    public void FfmpegMuxer_RealH264Mf_WritesMp4ForOddFrames()
    {
        AssertRealMux(321, 181);

        // Frames from the background encoder go through the same h264_mf muxer.
        var dir = Path.Combine(Path.GetTempPath(), "pulsecast-replay-" + Guid.NewGuid().ToString("N"));
        var now = TimeSpan.Zero;
        var frame = ReplayJpeg.SolidBgra(321, 181, 32, 64, 96);
        using var buffer = new ReplayBuffer
        {
            SaveDirectoryOverride = dir,
            MuxerOverride = new FfmpegReplayMp4Muxer(RealH264MfFactAttribute.FfmpegPath),
            ClockForTests = () => now
        };
        buffer.Enable(10);
        try
        {
            for (var i = 0; i < 2; i++)
            {
                buffer.QueueFrame(frame, 321, 181, TimeSpan.FromSeconds(1.0 / 30), buffer.Epoch);
                Assert.True(buffer.WaitForPendingEncodes(TimeSpan.FromSeconds(10)));
                now += TimeSpan.FromMilliseconds(500);
            }

            Assert.True(buffer.TrySaveReplay(out var path, out var error), error);
            Assert.True(FfmpegReplayMp4Muxer.LooksLikeMp4(path!));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    private static void AssertRealMux(int width, int height)
    {
        var ffmpeg = RealH264MfFactAttribute.FfmpegPath;
        var jpeg = ReplayJpeg.EncodeBgra(ReplayJpeg.SolidBgra(width, height, 32, 64, 96), width, height);
        var frames = Enumerable.Repeat(new ReplayJpegFrame(jpeg, TimeSpan.FromMilliseconds(33), width, height), 10).ToList();
        var output = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".mp4");
        try
        {
            Assert.True(new FfmpegReplayMp4Muxer(ffmpeg).TryMux(frames, output, out var error), error);
        }
        finally
        {
            File.Delete(output);
        }
    }

    [Fact]
    public async Task Flush_DiscardsInFlightEncodeFromBeforeFlush()
    {
        using var buffer = new ReplayBuffer();
        buffer.Enable(10);
        using var encodeStarted = new ManualResetEventSlim(false);
        using var releaseEncode = new ManualResetEventSlim(false);
        buffer.BeforeEncodeForTests = () =>
        {
            encodeStarted.Set();
            Assert.True(releaseEncode.Wait(TimeSpan.FromSeconds(5)));
        };

        var frame = ReplayJpeg.SolidBgra(16, 16, 1, 2, 3);
        var admit = Task.Run(() => buffer.AdmitFrame(frame, 16, 16, TimeSpan.FromSeconds(1.0 / 30.0)));
        Assert.True(encodeStarted.Wait(TimeSpan.FromSeconds(5)));
        buffer.Flush();
        releaseEncode.Set();
        await admit;

        Assert.Equal(0, buffer.BufferedFrameCount);
        Assert.Equal(0, buffer.BufferedBytes);
        Assert.Equal(0, buffer.BufferedSeconds);
    }

    [Fact]
    public void Honesty_DocumentsSoakGapAndMemoryCap()
    {
        Assert.Contains("soak", ReplayBuffer.SoakHonesty, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("not claimed proven green", ReplayBuffer.SoakHonesty, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("128 MiB", ReplayBuffer.MemoryCapHonesty, StringComparison.Ordinal);
        Assert.DoesNotContain("PulseCast Dev", ReplayBuffer.SoakHonesty, StringComparison.Ordinal);
    }

    private static ReplayBuffer CreateSaveableBuffer(string dir) => new()
    {
        SaveDirectoryOverride = dir,
        MuxerOverride = new StubReplayMp4Muxer()
    };
}
