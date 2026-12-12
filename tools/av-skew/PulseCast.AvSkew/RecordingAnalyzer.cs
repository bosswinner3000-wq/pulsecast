namespace PulseCast.AvSkew;

/// <summary>
/// Turns per-frame luma means + per-window audio energy into a skew report.
/// FrameRate and window duration convert indices → seconds.
/// </summary>
public static class RecordingAnalyzer
{
    public static SkewReport AnalyzeSeries(
        IReadOnlyList<double> frameLumaMeans,
        double videoFps,
        IReadOnlyList<double> audioEnergyWindows,
        double audioWindowSec,
        SkewTargets? targets = null,
        double lumaThreshold = 0.75,
        double audioThreshold = 0.35,
        int videoRefractoryFrames = 8,
        int audioRefractoryWindows = 4,
        string mode = "av-sync")
    {
        if (videoFps <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(videoFps));
        }

        if (audioWindowSec <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(audioWindowSec));
        }

        var flashIdx = PeakDetector.DetectRisingEdges(frameLumaMeans, lumaThreshold, videoRefractoryFrames);
        var beepIdx = PeakDetector.DetectRisingEdges(audioEnergyWindows, audioThreshold, audioRefractoryWindows);

        var flashSec = flashIdx.Select(i => i / videoFps).ToList();
        var beepSec = beepIdx.Select(i => i * audioWindowSec).ToList();
        var pairs = SkewMatcher.PairNearest(flashSec, beepSec);
        var report = SkewMatcher.Evaluate(pairs, targets, mode);
        // Honest measurement grain: whole-frame luma (~33 ms @ 30 fps) and 10 ms audio windows.
        report.VideoSamplePeriodMs = 1000.0 / videoFps;
        report.AudioSamplePeriodMs = audioWindowSec * 1000.0;
        return report;
    }

    /// <summary>
    /// RMS energy per fixed window over interleaved PCM s16le mono samples (normalized 0..1).
    /// </summary>
    public static double[] PcmS16LeMonoRmsWindows(ReadOnlySpan<byte> pcm, int sampleRate, double windowSec)
    {
        if (sampleRate <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleRate));
        }

        var samplesPerWindow = Math.Max(1, (int)Math.Round(sampleRate * windowSec));
        var sampleCount = pcm.Length / 2;
        var windowCount = sampleCount / samplesPerWindow;
        var result = new double[windowCount];

        for (var w = 0; w < windowCount; w++)
        {
            double sumSq = 0;
            var baseSample = w * samplesPerWindow;
            for (var i = 0; i < samplesPerWindow; i++)
            {
                var offset = (baseSample + i) * 2;
                short s = (short)(pcm[offset] | (pcm[offset + 1] << 8));
                var n = s / 32768.0;
                sumSq += n * n;
            }

            result[w] = Math.Sqrt(sumSq / samplesPerWindow);
        }

        return result;
    }

    /// <summary>
    /// Mean luma 0..1 for packed gray8 frames of known width×height.
    /// </summary>
    public static double[] Gray8FrameMeans(ReadOnlySpan<byte> gray, int width, int height)
    {
        if (width <= 0 || height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width));
        }

        var frameBytes = width * height;
        if (frameBytes == 0 || gray.Length < frameBytes)
        {
            return [];
        }

        var frameCount = gray.Length / frameBytes;
        var means = new double[frameCount];
        for (var f = 0; f < frameCount; f++)
        {
            long sum = 0;
            var start = f * frameBytes;
            for (var i = 0; i < frameBytes; i++)
            {
                sum += gray[start + i];
            }

            means[f] = sum / (255.0 * frameBytes);
        }

        return means;
    }
}
