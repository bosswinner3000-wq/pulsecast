namespace PulseCast.App.Capture;

/// <summary>
/// One plain mixer strip channel: level, mute, optional monitoring, and filters off until asked.
/// </summary>
public sealed class AudioMixerChannel
{
    private float _level = 1f;
    private float _peak;
    private float _gateEnvelope;
    private float _eqLowState;
    private float _eqHighState;
    private float _compEnvelope;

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

    /// <summary>Recent peak meter 0..1 (post-process).</summary>
    public float PeakLevel => Volatile.Read(ref _peak);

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
