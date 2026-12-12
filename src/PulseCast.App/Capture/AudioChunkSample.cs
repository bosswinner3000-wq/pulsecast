namespace PulseCast.App.Capture;

/// <summary>PCM audio chunk (interleaved little-endian) owned by the capture pipeline.</summary>
public sealed class AudioChunkSample : IDisposable
{
    private byte[]? _pcm;
    private bool _disposed;

    public AudioChunkSample(
        int sampleRate,
        int channels,
        int bitsPerSample,
        long timestamp100Ns,
        int generation,
        byte[] pcm,
        int byteLength,
        bool ownsBuffer = true)
    {
        if (sampleRate <= 0) throw new ArgumentOutOfRangeException(nameof(sampleRate));
        if (channels <= 0) throw new ArgumentOutOfRangeException(nameof(channels));
        if (bitsPerSample is not (16 or 32)) throw new ArgumentOutOfRangeException(nameof(bitsPerSample));
        ArgumentNullException.ThrowIfNull(pcm);
        if (byteLength < 0 || byteLength > pcm.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(byteLength));
        }

        SampleRate = sampleRate;
        Channels = channels;
        BitsPerSample = bitsPerSample;
        Timestamp100Ns = timestamp100Ns;
        Generation = generation;
        _pcm = pcm;
        ByteLength = byteLength;
        OwnsBuffer = ownsBuffer;
    }

    public int SampleRate { get; }
    public int Channels { get; }
    public int BitsPerSample { get; }
    public long Timestamp100Ns { get; }
    public int Generation { get; }
    public int ByteLength { get; }
    public bool OwnsBuffer { get; }

    public int Frames => ByteLength / ((BitsPerSample / 8) * Channels);

    public ReadOnlySpan<byte> Pcm
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _pcm!.AsSpan(0, ByteLength);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (OwnsBuffer)
        {
            _pcm = null;
        }
    }
}
