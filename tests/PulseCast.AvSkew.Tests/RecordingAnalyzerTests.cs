using System.Buffers.Binary;
using PulseCast.AvSkew;
using Xunit;

namespace PulseCast.AvSkew.Tests;

public class RecordingAnalyzerTests
{
    [Fact]
    public void AnalyzeSeries_RecoversInjected20msAudioLag()
    {
        const double fps = 30;
        const double windowSec = 0.01;
        var durationSec = 20.0;
        var frameCount = (int)(durationSec * fps);
        var windowCount = (int)(durationSec / windowSec);

        var luma = new double[frameCount];
        var energy = new double[windowCount];
        Array.Fill(luma, 0.05);
        Array.Fill(energy, 0.02);

        // Flashes at 5s, 10s, 15s; beeps 20 ms later.
        foreach (var t in new[] { 5.0, 10.0, 15.0 })
        {
            var fi = (int)Math.Round(t * fps);
            luma[fi] = 0.95;
            luma[fi + 1] = 0.95;

            var ai = (int)Math.Round((t + 0.020) / windowSec);
            energy[ai] = 0.8;
            energy[ai + 1] = 0.8;
        }

        var report = RecordingAnalyzer.AnalyzeSeries(
            luma,
            fps,
            energy,
            windowSec,
            new SkewTargets(),
            mode: "unit-series");

        Assert.Equal("PASS", report.Result);
        Assert.Equal(3, report.PairCount);
        Assert.InRange(report.SkewAtSettlingMs!.Value, 10, 30);
        Assert.True(Math.Abs(report.SkewChangeMs!.Value) <= 10);
        Assert.Equal(1000.0 / fps, report.VideoSamplePeriodMs);
        Assert.Equal(windowSec * 1000.0, report.AudioSamplePeriodMs);
    }

    [Fact]
    public void Gray8FrameMeans_AndPcmWindows_BasicShapes()
    {
        var frames = new byte[2 * 2 * 2]; // 2 frames, 2x2
        frames[0] = 255;
        frames[1] = 255;
        frames[2] = 255;
        frames[3] = 255;
        // frame1 stays 0
        var means = RecordingAnalyzer.Gray8FrameMeans(frames, 2, 2);
        Assert.Equal(2, means.Length);
        Assert.Equal(1.0, means[0], 3);
        Assert.Equal(0.0, means[1], 3);

        var pcm = new byte[480 * 2]; // 10 ms @ 48 kHz mono s16
        for (var i = 0; i < 480; i++)
        {
            BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(i * 2), (short)(i % 2 == 0 ? 16000 : -16000));
        }

        var windows = RecordingAnalyzer.PcmS16LeMonoRmsWindows(pcm, 48000, 0.01);
        Assert.Single(windows);
        Assert.True(windows[0] > 0.2);
    }
}
