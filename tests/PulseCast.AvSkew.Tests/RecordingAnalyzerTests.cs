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
        Assert.True(Math.Abs(report.SkewChangeMs!.Value) <= 33);
        Assert.Equal(1000.0 / fps, report.VideoSamplePeriodMs);
        Assert.Equal(windowSec * 1000.0, report.AudioSamplePeriodMs);
    }

    [Fact]
    public void AnalyzeSeries_DetectsQuarterFrameFlash_RelativeLuma()
    {
        const double fps = 30;
        const double windowSec = 0.01;
        const int width = 160;
        const int height = 90;
        var durationSec = 12.0;
        var frameCount = (int)(durationSec * fps);
        var windowCount = (int)(durationSec / windowSec);

        // Build gray frames: mostly black, with a white quarter-frame flash at t=5s.
        var gray = new byte[frameCount * width * height];
        var flashFrame = (int)Math.Round(5.0 * fps);
        var quarter = (width * height) / 4;
        for (var i = 0; i < quarter; i++)
        {
            gray[flashFrame * width * height + i] = 255;
        }

        var luma = RecordingAnalyzer.Gray8FrameMeans(gray, width, height);
        Assert.InRange(luma[flashFrame], 0.20, 0.30); // ~0.25 — below absolute 0.75

        var absoluteMiss = PeakDetector.DetectRisingEdges(luma, threshold: 0.75, refractorySamples: 8);
        Assert.Empty(absoluteMiss);

        var energy = new double[windowCount];
        Array.Fill(energy, 0.02);
        var beepAt = (int)Math.Round(5.020 / windowSec);
        energy[beepAt] = 0.9;
        energy[beepAt + 1] = 0.9;

        var report = RecordingAnalyzer.AnalyzeSeries(
            luma,
            fps,
            energy,
            windowSec,
            new SkewTargets(),
            mode: "unit-quarter-flash");

        Assert.Equal("PASS", report.Result);
        Assert.True(report.PairCount >= 1);
        Assert.InRange(report.SkewAtSettlingMs!.Value, 10, 40);
    }

    [Fact]
    public void ToneRelativeEnergy_RisesOn1kHzBeep()
    {
        const int sampleRate = 48000;
        const double windowSec = 0.01;
        var samplesPerWindow = (int)(sampleRate * windowSec);
        var windows = 80;
        var pcm = new byte[windows * samplesPerWindow * 2];

        // Ambient noise, then a 1 kHz tone burst in windows 40-42.
        var rng = new Random(7);
        for (var w = 0; w < windows; w++)
        {
            for (var i = 0; i < samplesPerWindow; i++)
            {
                var t = (w * samplesPerWindow + i) / (double)sampleRate;
                double sample = (rng.NextDouble() - 0.5) * 0.02;
                if (w is >= 40 and <= 42)
                {
                    sample += 0.4 * Math.Sin(2 * Math.PI * 1000 * t);
                }

                BinaryPrimitives.WriteInt16LittleEndian(
                    pcm.AsSpan((w * samplesPerWindow + i) * 2),
                    (short)Math.Clamp((int)(sample * 32767), short.MinValue, short.MaxValue));
            }
        }

        var relative = RecordingAnalyzer.PcmS16LeMonoToneRelativeEnergyWindows(pcm, sampleRate, windowSec);
        Assert.Equal(windows, relative.Length);
        Assert.True(relative[41] > relative[10] * 3);
        var jumps = PeakDetector.DetectRelativeJumps(relative, minJump: 0.08, baselineWindow: 40, refractorySamples: 4);
        Assert.Contains(jumps, i => i is >= 40 and <= 42);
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
