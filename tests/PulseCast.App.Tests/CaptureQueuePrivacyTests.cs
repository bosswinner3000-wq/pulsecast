using PulseCast.App.Capture;
using Xunit;

namespace PulseCast.App.Tests;

public class CaptureQueuePrivacyTests
{
    [Fact]
    public void BoundedQueue_DropsOldest_AndDisposes()
    {
        using var queue = new BoundedSampleQueue<VideoFrameSample>(2);
        var a = new VideoFrameSample(2, 2, 1, 1, new byte[16]);
        var b = new VideoFrameSample(2, 2, 2, 1, new byte[16]);
        var c = new VideoFrameSample(2, 2, 3, 1, new byte[16]);
        Assert.True(queue.TryEnqueue(a));
        Assert.True(queue.TryEnqueue(b));
        Assert.True(queue.TryEnqueue(c));
        Assert.Equal(1, queue.DroppedCount);
        Assert.Equal(2, queue.Count);
        Assert.True(queue.TryDequeue(out var first));
        Assert.Equal(2, first!.Timestamp100Ns);
        first.Dispose();
        Assert.True(queue.TryDequeue(out var second));
        Assert.Equal(3, second!.Timestamp100Ns);
        second.Dispose();
    }

    [Fact]
    public void PrivacyGate_BlocksAdmit_AndFlushesQueues()
    {
        var video = new BoundedSampleQueue<VideoFrameSample>(4);
        var mic = new BoundedSampleQueue<AudioChunkSample>(4);
        var loop = new BoundedSampleQueue<AudioChunkSample>(4);
        video.TryEnqueue(new VideoFrameSample(1, 1, 1, 1, new byte[4]));
        mic.TryEnqueue(new AudioChunkSample(48000, 2, 16, 1, 1, new byte[4], 4));
        loop.TryEnqueue(new AudioChunkSample(48000, 2, 16, 1, 1, new byte[4], 4));

        var privacy = new PrivacyGate();
        Assert.True(privacy.TryAdmit());
        privacy.PrivacyOff(video, mic, loop);
        Assert.True(privacy.IsPrivacyOff);
        Assert.False(privacy.TryAdmit());
        Assert.Equal(0, video.Count);
        Assert.Equal(0, mic.Count);
        Assert.Equal(0, loop.Count);

        privacy.EnableCapture();
        Assert.True(privacy.TryAdmit());
    }

    [Fact]
    public async Task CaptureSession_GenerationIncrements_OnRestart()
    {
        var session = new CaptureSession(video: null, microphone: null, loopback: null);
        Assert.Equal(0, session.Generation);
        await session.StartAsync();
        Assert.Equal(1, session.Generation);
        await session.StopAsync(); // Stop bumps generation to invalidate in-flight mixers
        Assert.Equal(2, session.Generation);
        await session.StartAsync();
        Assert.Equal(3, session.Generation);
        await session.DisposeAsync();
    }

    [Fact]
    public void CopyAccounting_TracksBridgeBytes()
    {
        var copies = new CopyAccounting();
        copies.AddGpuToCpu(100);
        copies.AddCpuFormatConversion(40);
        copies.AddPipeWrite(100);
        copies.AddPublishedVideo();
        copies.AddDroppedVideo();
        var summary = copies.Summarize();
        Assert.Contains("bridge=cpu-copy", summary, StringComparison.Ordinal);
        Assert.Contains("gpu→cpu=100B", summary, StringComparison.Ordinal);
        Assert.Contains("v_pub=1", summary, StringComparison.Ordinal);
        Assert.Contains("v_drop=1", summary, StringComparison.Ordinal);
    }

    [Fact]
    public void AudioMix_ClipsInsteadOfWrapping()
    {
        var loud = new byte[4];
        BitConverter.TryWriteBytes(loud.AsSpan(0, 2), short.MaxValue);
        BitConverter.TryWriteBytes(loud.AsSpan(2, 2), short.MaxValue);
        var mixed = AudioFormatConverter.MixS16Stereo(loud, loud);
        Assert.Equal(short.MaxValue, BitConverter.ToInt16(mixed, 0));
        Assert.Equal(short.MaxValue, BitConverter.ToInt16(mixed, 2));
    }

    [Fact]
    public void VideoFrame_RejectsZeroSize()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new VideoFrameSample(0, 10, 1, 1, new byte[40]));
    }

    [Fact]
    public void BgraScaler_EvenFloor_AndLetterboxPreservesByteCount()
    {
        Assert.Equal(1280, BgraScaler.EvenFloor(1280));
        Assert.Equal(1280, BgraScaler.EvenFloor(1281));
        Assert.Equal(2, BgraScaler.EvenFloor(1));

        var src = new byte[4 * 4 * 4];
        for (var i = 0; i < src.Length; i++) src[i] = 0x80;
        var fitted = BgraScaler.FitLetterbox(src, 4, 4, 8, 6);
        Assert.Equal(8 * 6 * 4, fitted.Length);
    }
}
