namespace PulseCast.App.Capture;

/// <summary>
/// One plain mixer strip channel: level, mute, optional monitoring, and filters off until asked.
/// Control flags are written from the UI thread and read on the mix thread.
/// Milestone 4.2 adds filter delay reporting, measured sync status, and a manual offset.
/// </summary>
public sealed class AudioMixerChannel
{
    public const double MinManualSyncOffsetMs = -250;
    public const double MaxManualSyncOffsetMs = 250;
    /// <summary>Absolute measured skew at or below this is shown as "In sync".</summary>
    public const double InSyncAbsMs = 10.0;

    private readonly object _gate = new();
    private float _level = 1f;
    private float _peak;
    private int _muted;
    private int _monitoring;
    private int _noiseReduction;
    private int _eq;
    private int _compressor;
    private float _gateEnvelope;
    private readonly float[] _eqLowState = new float[2];
    private readonly float[] _eqHighState = new float[2];
    private float _compEnvelope;
    private long _lastPeakTickMs;
    private double _manualSyncOffsetMs;
    private double? _measuredSkewMs;

    /// <summary>Drop a held peak to zero after this idle gap with no processed chunks.</summary>
    internal const int MeterIdleDropMs = 300;

    public AudioMixerChannel(AudioMixerChannelId id, string plainName)
    {
        Id = id;
        PlainName = plainName ?? throw new ArgumentNullException(nameof(plainName));
    }

    public AudioMixerChannelId Id { get; }
    public string PlainName { get; }

    /// <summary>Linear gain 0..1. Default 1 (full). Non-finite values clamp to 0.</summary>
    public float Level
    {
        get
        {
            lock (_gate)
            {
                return _level;
            }
        }
        set
        {
            var clamped = float.IsFinite(value) ? Math.Clamp(value, 0f, 1f) : 0f;
            lock (_gate)
            {
                _level = clamped;
            }
        }
    }

    public bool IsMuted
    {
        get => Volatile.Read(ref _muted) != 0;
        set
        {
            var next = value ? 1 : 0;
            if (Interlocked.Exchange(ref _muted, next) != next) Interlocked.Increment(ref _muteChanges);
        }
    }

    private int _muteChanges;

    /// <summary>Counts mute changes, so the hotkey can tell when someone else changed this channel.</summary>
    internal int MuteChanges => Volatile.Read(ref _muteChanges);

    /// <summary>
    /// Optional headphone monitoring, off until the user asks. The mixer never changes program audio for it.
    /// </summary>
    public bool MonitoringEnabled
    {
        get => Volatile.Read(ref _monitoring) != 0;
        set => Volatile.Write(ref _monitoring, value ? 1 : 0);
    }

    /// <summary>Plain "Reduce noise" — soft gate; off until asked.</summary>
    public bool NoiseReductionEnabled
    {
        get => Volatile.Read(ref _noiseReduction) != 0;
        set => Volatile.Write(ref _noiseReduction, value ? 1 : 0);
    }

    /// <summary>Gentle presence EQ; off until asked.</summary>
    public bool EqEnabled
    {
        get => Volatile.Read(ref _eq) != 0;
        set => Volatile.Write(ref _eq, value ? 1 : 0);
    }

    /// <summary>Peak compressor; off until asked.</summary>
    public bool CompressorEnabled
    {
        get => Volatile.Read(ref _compressor) != 0;
        set => Volatile.Write(ref _compressor, value ? 1 : 0);
    }

    /// <summary>
    /// Manual sync offset (ms) behind Advanced. Positive = later; negative = earlier.
    /// Clamped to <see cref="MinManualSyncOffsetMs"/>..<see cref="MaxManualSyncOffsetMs"/>.
    /// Non-finite values clamp to 0.
    /// </summary>
    public double ManualSyncOffsetMs
    {
        get
        {
            lock (_gate)
            {
                return _manualSyncOffsetMs;
            }
        }
        set
        {
            var clamped = double.IsFinite(value)
                ? Math.Clamp(value, MinManualSyncOffsetMs, MaxManualSyncOffsetMs)
                : 0.0;
            lock (_gate)
            {
                _manualSyncOffsetMs = clamped;
            }
        }
    }

    /// <summary>
    /// Sum of declared delays for enabled filters. Zero when all filters are off.
    /// </summary>
    public double ReportedFilterDelayMs
    {
        get
        {
            var total = 0.0;
            if (NoiseReductionEnabled) total += AudioFilterLatency.NoiseReductionMs;
            if (EqEnabled) total += AudioFilterLatency.EqMs;
            if (CompressorEnabled) total += AudioFilterLatency.CompressorMs;
            return total;
        }
    }

    /// <summary>Last measured A/V (or source) skew in ms; null until measured. Positive = late.</summary>
    public double? MeasuredSkewMs
    {
        get
        {
            lock (_gate)
            {
                return _measuredSkewMs;
            }
        }
    }

    /// <summary>Plain sync status from measured values only — never invented from filter delay.</summary>
    public string SyncStatusPlain => FormatSyncStatus(PlainName, MeasuredSkewMs);

    /// <summary>
    /// Recent peak meter 0..1 (post-process). Drops to 0 when no chunk has been
    /// processed for <see cref="MeterIdleDropMs"/>; never invents a simulated level.
    /// </summary>
    public float PeakLevel
    {
        get
        {
            lock (_gate)
            {
                if (_peak <= 0f || _lastPeakTickMs == 0)
                {
                    return 0f;
                }

                if (Environment.TickCount64 - _lastPeakTickMs > MeterIdleDropMs)
                {
                    _peak = 0f;
                    return 0f;
                }

                return _peak;
            }
        }
    }

    /// <summary>
    /// Record a measured skew (ms). Null or non-finite values clear back to "Not measured yet".
    /// </summary>
    public void SetMeasuredSkewMs(double? skewMs)
    {
        lock (_gate)
        {
            _measuredSkewMs = skewMs is double value && double.IsFinite(value) ? value : null;
        }
    }

    /// <summary>
    /// Plain-English sync line. Examples: "In sync", "Mic about 40 ms late".
    /// </summary>
    public static string FormatSyncStatus(string plainName, double? measuredSkewMs, double inSyncAbsMs = InSyncAbsMs)
    {
        if (measuredSkewMs is null || !double.IsFinite(measuredSkewMs.Value))
        {
            return "Not measured yet";
        }

        var skew = measuredSkewMs.Value;
        if (Math.Abs(skew) <= inSyncAbsMs)
        {
            return "In sync";
        }

        var label = plainName switch
        {
            "Microphone" => "Mic",
            "Desktop audio" => "Desktop",
            _ => plainName
        };
        var ms = (int)Math.Round(Math.Abs(skew));
        return skew > 0
            ? $"{label} about {ms} ms late"
            : $"{label} about {ms} ms early";
    }

    internal void ResetMeter()
    {
        lock (_gate)
        {
            Volatile.Write(ref _peak, 0f);
            Volatile.Write(ref _lastPeakTickMs, 0);
            _gateEnvelope = 0f;
            Array.Clear(_eqLowState);
            Array.Clear(_eqHighState);
            _compEnvelope = 0f;
        }
    }

    private void PublishPeak(float peak)
    {
        lock (_gate)
        {
            // Publish tick and peak together so a concurrent PeakLevel read cannot
            // observe peak > 0 with last tick still 0 and then clear the live meter.
            _lastPeakTickMs = peak > 0f ? Environment.TickCount64 : 0;
            _peak = peak;
        }
    }

    /// <summary>Applies mute, level, and enabled filters in-place on s16 interleaved stereo PCM.</summary>
    internal void ProcessS16Stereo(Span<byte> pcm)
    {
        if (pcm.Length < 2)
        {
            return;
        }

        var length = pcm.Length - (pcm.Length % 2);
        var muted = IsMuted;
        float gain;
        var noise = NoiseReductionEnabled;
        var eq = EqEnabled;
        var compressor = CompressorEnabled;
        lock (_gate)
        {
            gain = _level;
        }

        if (muted || gain <= 0f)
        {
            pcm[..length].Clear();
            PublishPeak(0f);
            return;
        }

        var peak = 0f;

        lock (_gate)
        {
            for (var i = 0; i < length; i += 2)
            {
                var sample = BitConverter.ToInt16(pcm.Slice(i, 2));
                var x = sample / 32768f;

                if (noise)
                {
                    x = ApplyNoiseGate(x);
                }

                if (eq)
                {
                    x = ApplyEq(x, (i / 2) & 1);
                }

                if (compressor)
                {
                    x = ApplyCompressor(x);
                }

                x *= gain;
                x = Math.Clamp(x, -1f, 1f);
                peak = Math.Max(peak, Math.Abs(x));
                var y = (short)Math.Clamp((int)Math.Round(x * 32767f), short.MinValue, short.MaxValue);
                BitConverter.TryWriteBytes(pcm.Slice(i, 2), y);
            }
        }

        PublishPeak(peak);
    }

    /// <summary>
    /// Soft noise gate: attenuate when the envelope stays below a low threshold.
    /// Useful for mic hiss without a VST rack.
    /// </summary>
    private float ApplyNoiseGate(float x)
    {
        const float threshold = 0.003f; // ~100/32768
        const float attack = 0.2f;
        const float release = 0.02f;
        var abs = Math.Abs(x);
        _gateEnvelope += (abs > _gateEnvelope ? attack : release) * (abs - _gateEnvelope);
        if (_gateEnvelope < threshold)
        {
            return 0f;
        }

        // Soft open just above threshold.
        var open = Math.Clamp((_gateEnvelope - threshold) / threshold, 0f, 1f);
        return x * open;
    }

    /// <summary>Very light presence EQ: gentle low cut + mild high shelf, with state per stereo side.</summary>
    private float ApplyEq(float x, int side)
    {
        // One-pole low-pass residual for bass; subtract a fraction (high-pass feel).
        const float lowAlpha = 0.08f;
        _eqLowState[side] += lowAlpha * (x - _eqLowState[side]);
        var highPassed = x - (0.35f * _eqLowState[side]);

        // Mild high shelf via fast follower.
        const float highAlpha = 0.35f;
        _eqHighState[side] += highAlpha * (highPassed - _eqHighState[side]);
        var shelved = highPassed + 0.12f * (highPassed - _eqHighState[side]);
        return shelved;
    }

    /// <summary>Simple peak compressor above ~-6 dBFS.</summary>
    private float ApplyCompressor(float x)
    {
        const float threshold = 0.5f;
        const float ratio = 4f;
        const float attack = 0.25f;
        const float release = 0.05f;
        var abs = Math.Abs(x);
        _compEnvelope += (abs > _compEnvelope ? attack : release) * (abs - _compEnvelope);
        if (_compEnvelope <= threshold)
        {
            return x;
        }

        var over = _compEnvelope - threshold;
        var compressed = threshold + over / ratio;
        var gain = compressed / Math.Max(_compEnvelope, 1e-6f);
        return x * gain;
    }
}
