namespace PulseCast.App.Capture;

/// <summary>
/// One plain mixer strip channel: level, mute, optional monitoring, and filters off until asked.
/// Milestone 4.2 adds filter delay reporting, measured sync status, and a manual offset.
/// </summary>
public sealed class AudioMixerChannel
{
    public const double MinManualSyncOffsetMs = -250;
    public const double MaxManualSyncOffsetMs = 250;
    /// <summary>Absolute measured skew at or below this is shown as "In sync".</summary>
    public const double InSyncAbsMs = 10.0;

    private float _level = 1f;
    private float _peak;
    private float _gateEnvelope;
    private float _eqLowState;
    private float _eqHighState;
    private float _compEnvelope;
    private double _manualSyncOffsetMs;
    private double? _measuredSkewMs;

    public AudioMixerChannel(AudioMixerChannelId id, string plainName)
    {
        Id = id;
        PlainName = plainName ?? throw new ArgumentNullException(nameof(plainName));
    }

    public AudioMixerChannelId Id { get; }
    public string PlainName { get; }

    /// <summary>Linear gain 0..1. Default 1 (full).</summary>
    public float Level
    {
        get => _level;
        set => _level = Math.Clamp(value, 0f, 1f);
    }

    public bool IsMuted { get; set; }

    /// <summary>Optional local listen mark — off until the user asks.</summary>
    public bool MonitoringEnabled { get; set; }

    /// <summary>Plain "Reduce noise" — soft gate; off until asked.</summary>
    public bool NoiseReductionEnabled { get; set; }

    /// <summary>Gentle presence EQ; off until asked.</summary>
    public bool EqEnabled { get; set; }

    /// <summary>Peak compressor; off until asked.</summary>
    public bool CompressorEnabled { get; set; }

    /// <summary>
    /// Manual sync offset (ms) behind Advanced. Positive = later; negative = earlier.
    /// Clamped to <see cref="MinManualSyncOffsetMs"/>..<see cref="MaxManualSyncOffsetMs"/>.
    /// </summary>
    public double ManualSyncOffsetMs
    {
        get => _manualSyncOffsetMs;
        set => _manualSyncOffsetMs = Math.Clamp(value, MinManualSyncOffsetMs, MaxManualSyncOffsetMs);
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
    public double? MeasuredSkewMs => _measuredSkewMs;

    /// <summary>Plain sync status from measured values only — never invented from filter delay.</summary>
    public string SyncStatusPlain => FormatSyncStatus(PlainName, _measuredSkewMs);

    /// <summary>Recent peak meter 0..1 (post-process).</summary>
    public float PeakLevel => Volatile.Read(ref _peak);

    /// <summary>Record a measured skew (ms). Null clears back to "Not measured yet".</summary>
    public void SetMeasuredSkewMs(double? skewMs) => _measuredSkewMs = skewMs;

    /// <summary>
    /// Plain-English sync line. Examples: "In sync", "Mic about 40 ms late".
    /// </summary>
    public static string FormatSyncStatus(string plainName, double? measuredSkewMs, double inSyncAbsMs = InSyncAbsMs)
    {
        if (measuredSkewMs is null)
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
        Volatile.Write(ref _peak, 0f);
        _gateEnvelope = 0f;
        _eqLowState = 0f;
        _eqHighState = 0f;
        _compEnvelope = 0f;
    }

    /// <summary>Applies mute, level, and enabled filters in-place on s16 interleaved stereo PCM.</summary>
    internal void ProcessS16Stereo(Span<byte> pcm)
    {
        if (pcm.Length < 2)
        {
            return;
        }

        var length = pcm.Length - (pcm.Length % 2);
        if (IsMuted || Level <= 0f)
        {
            pcm[..length].Clear();
            Volatile.Write(ref _peak, 0f);
            return;
        }

        var gain = Level;
        var peak = 0f;

        for (var i = 0; i < length; i += 2)
        {
            var sample = BitConverter.ToInt16(pcm.Slice(i, 2));
            var x = sample / 32768f;

            if (NoiseReductionEnabled)
            {
                x = ApplyNoiseGate(x);
            }

            if (EqEnabled)
            {
                x = ApplyEq(x);
            }

            if (CompressorEnabled)
            {
                x = ApplyCompressor(x);
            }

            x *= gain;
            x = Math.Clamp(x, -1f, 1f);
            peak = Math.Max(peak, Math.Abs(x));
            var y = (short)Math.Clamp((int)Math.Round(x * 32767f), short.MinValue, short.MaxValue);
            BitConverter.TryWriteBytes(pcm.Slice(i, 2), y);
        }

        Volatile.Write(ref _peak, peak);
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

    /// <summary>Very light presence EQ: gentle low cut + mild high shelf.</summary>
    private float ApplyEq(float x)
    {
        // One-pole low-pass residual for bass; subtract a fraction (high-pass feel).
        const float lowAlpha = 0.08f;
        _eqLowState += lowAlpha * (x - _eqLowState);
        var highPassed = x - (0.35f * _eqLowState);

        // Mild high shelf via fast follower.
        const float highAlpha = 0.35f;
        _eqHighState += highAlpha * (highPassed - _eqHighState);
        var shelved = highPassed + 0.12f * (highPassed - _eqHighState);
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
