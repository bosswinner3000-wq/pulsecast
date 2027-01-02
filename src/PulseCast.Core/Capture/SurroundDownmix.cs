using System.Numerics;

namespace PulseCast.App.Capture;

/// <summary>
/// Folds surround audio into stereo: front channels at full level, center and surround
/// channels at -3 dB, the LFE channel left out. Sums are clipped by the caller.
/// </summary>
internal sealed class SurroundDownmix
{
    private const float Half = 0.70710678f;
    private readonly float[] _left;
    private readonly float[] _right;

    /// <param name="channelMask">WAVEFORMATEXTENSIBLE speaker mask, or 0 for the usual layout.</param>
    public SurroundDownmix(int channels, uint channelMask = 0)
    {
        var mask = BitOperations.PopCount(channelMask) == channels ? channelMask : DefaultMask(channels);
        _left = new float[channels];
        _right = new float[channels];
        var channel = 0;
        for (var bit = 0; bit < 32 && channel < channels; bit++)
        {
            var speaker = 1u << bit;
            if ((mask & speaker) == 0) continue;
            (_left[channel], _right[channel]) = Gains(speaker);
            channel++;
        }
    }

    public int Channels => _left.Length;

    public byte[] FromFloat32(ReadOnlySpan<byte> source)
    {
        var samples = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(source);
        var frames = samples.Length / Channels;
        var output = new byte[frames * 4];
        for (var f = 0; f < frames; f++)
        {
            float left = 0, right = 0;
            for (var c = 0; c < Channels; c++)
            {
                var s = samples[f * Channels + c];
                left += s * _left[c];
                right += s * _right[c];
            }

            Write(output, f, left * short.MaxValue, right * short.MaxValue);
        }

        return output;
    }

    public byte[] FromS16(ReadOnlySpan<byte> source)
    {
        var samples = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, short>(source);
        var frames = samples.Length / Channels;
        var output = new byte[frames * 4];
        for (var f = 0; f < frames; f++)
        {
            float left = 0, right = 0;
            for (var c = 0; c < Channels; c++)
            {
                float s = samples[f * Channels + c];
                left += s * _left[c];
                right += s * _right[c];
            }

            Write(output, f, left, right);
        }

        return output;
    }

    private static void Write(byte[] output, int frame, float left, float right)
    {
        BitConverter.TryWriteBytes(output.AsSpan(frame * 4, 2), Clip(left));
        BitConverter.TryWriteBytes(output.AsSpan(frame * 4 + 2, 2), Clip(right));
    }

    private static short Clip(float value)
        => (short)Math.Clamp((int)MathF.Round(value), short.MinValue, short.MaxValue);

    private static uint DefaultMask(int channels) => channels switch
    {
        3 => 0x7,   // 3.0
        4 => 0x33,  // quad
        5 => 0x37,  // 5.0
        6 => 0x3F,  // 5.1
        7 => 0x13F, // 6.1
        8 => 0x63F, // 7.1
        _ => 0x3    // Unknown layout: keep the first two channels.
    };

    private static (float Left, float Right) Gains(uint speaker) => speaker switch
    {
        0x1 => (1f, 0f),
        0x2 => (0f, 1f),
        0x8 => (0f, 0f),                                   // LFE
        0x10 or 0x40 or 0x200 or 0x1000 or 0x8000 => (Half, 0f),
        0x20 or 0x80 or 0x400 or 0x4000 or 0x20000 => (0f, Half),
        0x4 or 0x100 or 0x800 or 0x2000 or 0x10000 => (Half, Half),
        _ => (0f, 0f)
    };
}
