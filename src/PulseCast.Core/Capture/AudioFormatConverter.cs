namespace PulseCast.App.Capture;

/// <summary>
/// Minimal PCM helpers: s16 stereo mix of mic + loopback with clipping protection.
/// Monitor-feedback policy: loopback is mixed at full level; mic at full level; sum clipped to Int16.
/// </summary>
public static class AudioFormatConverter
{
    public const int TargetSampleRate = 48_000;
    public const int TargetChannels = 2;
    public const int TargetBitsPerSample = 16;

    public static int TargetBytesPerSecond =>
        TargetSampleRate * TargetChannels * (TargetBitsPerSample / 8);

    /// <summary>
    /// Mixes equal-length s16 interleaved stereo buffers with saturation.
    /// </summary>
    public static byte[] MixS16Stereo(ReadOnlySpan<byte> mic, ReadOnlySpan<byte> loopback)
    {
        var length = Math.Min(mic.Length, loopback.Length);
        length -= length % 2;
        var output = new byte[length];
        for (var i = 0; i < length; i += 2)
        {
            var a = BitConverter.ToInt16(mic.Slice(i, 2));
            var b = BitConverter.ToInt16(loopback.Slice(i, 2));
            var sum = a + b;
            if (sum > short.MaxValue) sum = short.MaxValue;
            if (sum < short.MinValue) sum = short.MinValue;
            BitConverter.TryWriteBytes(output.AsSpan(i, 2), (short)sum);
        }

        return output;
    }

    /// <summary>
    /// Downmixes planar-or-interleaved s16 to stereo s16 by taking min(channels,2) and duplicating mono.
    /// Does not resample — callers should prefer matching device rates or accept rate as source.
    /// </summary>
    public static byte[] ToS16InterleavedStereo(ReadOnlySpan<byte> source, int channels, int bitsPerSample)
    {
        if (bitsPerSample != 16)
        {
            throw new NotSupportedException("Only 16-bit PCM is supported in the 1.3 baseline mixer.");
        }

        if (channels <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(channels));
        }

        var bytesPerFrame = channels * 2;
        var frames = source.Length / bytesPerFrame;
        var output = new byte[frames * 4];
        for (var f = 0; f < frames; f++)
        {
            var src = f * bytesPerFrame;
            short left = BitConverter.ToInt16(source.Slice(src, 2));
            short right = channels == 1
                ? left
                : BitConverter.ToInt16(source.Slice(src + 2, 2));
            BitConverter.TryWriteBytes(output.AsSpan(f * 4, 2), left);
            BitConverter.TryWriteBytes(output.AsSpan(f * 4 + 2, 2), right);
        }

        return output;
    }

    /// <summary>
    /// Naive linear resampler from any positive rate to <see cref="TargetSampleRate"/> for s16 stereo.
    /// </summary>
    public static byte[] ResampleS16Stereo(ReadOnlySpan<byte> source, int sourceRate)
    {
        if (sourceRate <= 0) throw new ArgumentOutOfRangeException(nameof(sourceRate));
        if (sourceRate == TargetSampleRate)
        {
            return source.ToArray();
        }

        var srcFrames = source.Length / 4;
        if (srcFrames <= 1)
        {
            return source.ToArray();
        }

        var dstFrames = (int)((long)srcFrames * TargetSampleRate / sourceRate);
        var output = new byte[dstFrames * 4];
        for (var i = 0; i < dstFrames; i++)
        {
            var srcPos = i * (double)(srcFrames - 1) / Math.Max(1, dstFrames - 1);
            var i0 = (int)srcPos;
            var i1 = Math.Min(i0 + 1, srcFrames - 1);
            var t = srcPos - i0;
            for (var ch = 0; ch < 2; ch++)
            {
                var s0 = BitConverter.ToInt16(source.Slice(i0 * 4 + ch * 2, 2));
                var s1 = BitConverter.ToInt16(source.Slice(i1 * 4 + ch * 2, 2));
                var mixed = (short)Math.Clamp((int)Math.Round(s0 + (s1 - s0) * t), short.MinValue, short.MaxValue);
                BitConverter.TryWriteBytes(output.AsSpan(i * 4 + ch * 2, 2), mixed);
            }
        }

        return output;
    }
}
