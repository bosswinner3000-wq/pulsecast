namespace PulseCast.AvSkew;

/// <summary>
/// Turns per-frame luma means + per-window audio energy into a skew report.
/// FrameRate and window duration convert indices → seconds.
/// Flash = jump from rolling baseline luma; beep = 1 kHz band energy vs surrounding.
/// </summary>
public static class RecordingAnalyzer
{
    /// <summary>Default minimum luma jump above rolling baseline (catches ~quarter-frame flashes).</summary>
    public const double DefaultLumaJump = 0.12;

    /// <summary>Default minimum relative jump for 1 kHz band energy vs local baseline.</summary>
    public const double DefaultToneJump = 0.08;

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
        string mode = "av-sync",
        bool useRelativeDetection = true,
        double lumaJump = DefaultLumaJump,
        double toneJump = DefaultToneJump,
        int lumaBaselineFrames = 30,
        int toneBaselineWindows = 40)
    {
        if (videoFps <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(videoFps));
        }

        if (audioWindowSec <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(audioWindowSec));
        }

        IReadOnlyList<int> flashIdx;
        IReadOnlyList<int> beepIdx;
        if (useRelativeDetection)
        {
            flashIdx = PeakDetector.DetectRelativeJumps(
                frameLumaMeans,
                lumaJump,
                lumaBaselineFrames,
                videoRefractoryFrames);
            beepIdx = PeakDetector.DetectRelativeJumps(
                audioEnergyWindows,
                toneJump,
                toneBaselineWindows,
                audioRefractoryWindows);
        }
        else
        {
            // Legacy absolute thresholds (kept for unit comparisons / debugging).
            flashIdx = PeakDetector.DetectRisingEdges(frameLumaMeans, lumaThreshold, videoRefractoryFrames);
            beepIdx = PeakDetector.DetectRisingEdges(audioEnergyWindows, audioThreshold, audioRefractoryWindows);
        }

        var flashSec = flashIdx.Select(i => i / videoFps).ToList();
        var beepSec = beepIdx.Select(i => i * audioWindowSec).ToList();
        return Score(flashSec, beepSec, videoFps, audioWindowSec, targets, mode);
    }

    /// <summary>Scores a decoded recording from frame luma and raw 1 kHz tone magnitudes.</summary>
    public static SkewReport AnalyzeRecording(
        IReadOnlyList<double> frameLumaMeans,
        double videoFps,
        IReadOnlyList<double> toneMagnitudes,
        double audioWindowSec,
        SkewTargets? targets = null,
        string mode = "av-sync")
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(videoFps);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(audioWindowSec);
        var flashSec = PeakDetector.DetectRelativeJumps(frameLumaMeans, DefaultLumaJump, 30, 8)
            .Select(i => i / videoFps).ToList();
        var beepSec = PeakDetector.DetectToneOnsets(toneMagnitudes).Select(i => i * audioWindowSec).ToList();
        return Score(flashSec, beepSec, videoFps, audioWindowSec, targets, mode);
    }

    private static SkewReport Score(
        List<double> flashSec, List<double> beepSec, double videoFps, double audioWindowSec,
        SkewTargets? targets, string mode)
    {
        var pairs = SkewMatcher.PairNearest(flashSec, beepSec);
        var report = SkewMatcher.Evaluate(pairs, targets, mode);
        // Honest measurement grain: whole-frame luma (~33 ms @ 30 fps) and 10 ms audio windows.
        report.VideoSamplePeriodMs = 1000.0 / videoFps;
        report.AudioSamplePeriodMs = audioWindowSec * 1000.0;
        return report;
    }

    /// <summary>
    /// RMS energy per fixed window over interleaved PCM s16le mono samples (normalized 0..1).
    /// Prefer <see cref="PcmS16LeMonoToneRelativeEnergyWindows"/> for beep detection.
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
    /// Goertzel magnitude at <paramref name="toneHz"/> per window, normalized by a short
    /// surrounding median so a 1 kHz beep rises above ambient without an absolute RMS gate.
    /// </summary>
    public static double[] PcmS16LeMonoToneRelativeEnergyWindows(
        ReadOnlySpan<byte> pcm,
        int sampleRate,
        double windowSec,
        double toneHz = 1000.0,
        int surroundRadius = 8)
    {
        if (sampleRate <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleRate));
        }

        if (windowSec <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(windowSec));
        }

        if (toneHz <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(toneHz));
        }

        var samplesPerWindow = Math.Max(1, (int)Math.Round(sampleRate * windowSec));
        var sampleCount = pcm.Length / 2;
        var windowCount = sampleCount / samplesPerWindow;
        if (windowCount == 0)
        {
            return [];
        }

        var raw = new double[windowCount];
        for (var w = 0; w < windowCount; w++)
        {
            raw[w] = GoertzelMagnitude(pcm, w * samplesPerWindow, samplesPerWindow, sampleRate, toneHz);
        }

        var relative = new double[windowCount];
        surroundRadius = Math.Max(1, surroundRadius);
        for (var w = 0; w < windowCount; w++)
        {
            var lo = Math.Max(0, w - surroundRadius);
            var hi = Math.Min(windowCount - 1, w + surroundRadius);
            var neighbors = new List<double>(hi - lo);
            for (var i = lo; i <= hi; i++)
            {
                if (i == w)
                {
                    continue;
                }

                neighbors.Add(raw[i]);
            }

            var baseline = neighbors.Count == 0 ? 0.0 : neighbors.OrderBy(static v => v).ElementAt(neighbors.Count / 2);
            relative[w] = baseline <= 1e-9 ? raw[w] : Math.Max(0.0, (raw[w] - baseline) / (baseline + 1e-9));
        }

        return relative;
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

    private static double GoertzelMagnitude(
        ReadOnlySpan<byte> pcm,
        int startSample,
        int sampleCount,
        int sampleRate,
        double toneHz)
    {
        var k = (int)Math.Round(toneHz * sampleCount / sampleRate);
        var omega = 2.0 * Math.PI * k / sampleCount;
        var coeff = 2.0 * Math.Cos(omega);
        double sPrev = 0;
        double sPrev2 = 0;
        for (var i = 0; i < sampleCount; i++)
        {
            var offset = (startSample + i) * 2;
            if (offset + 1 >= pcm.Length)
            {
                break;
            }

            short s = (short)(pcm[offset] | (pcm[offset + 1] << 8));
            var sample = s / 32768.0;
            var sCurrent = sample + coeff * sPrev - sPrev2;
            sPrev2 = sPrev;
            sPrev = sCurrent;
        }

        var real = sPrev - sPrev2 * Math.Cos(omega);
        var imag = sPrev2 * Math.Sin(omega);
        return Math.Sqrt(real * real + imag * imag) / sampleCount;
    }
}
