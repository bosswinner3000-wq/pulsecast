namespace PulseCast.App.Capture;

/// <summary>
/// Fixed-size PCM delay line for Milestone 4.2 sync compensation.
/// Delays s16 interleaved stereo audio by a whole number of milliseconds.
/// </summary>
public sealed class AudioDelayBuffer
{
    private const int FrameBytes = 4; // s16 stereo
    private readonly int _bytesPerMs;
    private byte[] _buffer = [];
    private int _delayBytes;
    private int _pos;

    public AudioDelayBuffer(int sampleRate = 48_000, int channels = 2, int bitsPerSample = 16)
    {
        if (sampleRate <= 0) throw new ArgumentOutOfRangeException(nameof(sampleRate));
        if (channels <= 0) throw new ArgumentOutOfRangeException(nameof(channels));
        if (bitsPerSample <= 0 || bitsPerSample % 8 != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(bitsPerSample));
        }

        _bytesPerMs = sampleRate / 1000 * channels * (bitsPerSample / 8);
        if (_bytesPerMs <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleRate), "Delay line needs at least 1 byte per ms.");
        }
    }

    public double DelayMs => _bytesPerMs == 0 ? 0 : (double)_delayBytes / _bytesPerMs;

    /// <summary>Set delay in milliseconds (clamped ≥ 0). Resets the line when the size changes.</summary>
    public void SetDelayMs(double delayMs)
    {
        var ms = Math.Max(0, delayMs);
        var bytes = (int)Math.Round(ms * _bytesPerMs);
        bytes -= bytes % FrameBytes;
        if (bytes == _delayBytes && _buffer.Length == bytes)
        {
            return;
        }

        _delayBytes = bytes;
        _buffer = bytes == 0 ? [] : new byte[bytes];
        _pos = 0;
    }

    /// <summary>
    /// In-place: replace <paramref name="quantum"/> with delayed audio; store current into the line.
    /// Until the line is full, output is silence (zeros).
    /// </summary>
    public void Process(Span<byte> quantum)
    {
        if (_delayBytes == 0 || _buffer.Length == 0)
        {
            return;
        }

        var length = quantum.Length - (quantum.Length % FrameBytes);
        for (var i = 0; i < length; i += FrameBytes)
        {
            Span<byte> delayed = stackalloc byte[FrameBytes];
            _buffer.AsSpan(_pos, FrameBytes).CopyTo(delayed);
            quantum.Slice(i, FrameBytes).CopyTo(_buffer.AsSpan(_pos, FrameBytes));
            delayed.CopyTo(quantum.Slice(i, FrameBytes));
            _pos = (_pos + FrameBytes) % _delayBytes;
        }
    }

    public void Reset()
    {
        if (_buffer.Length > 0)
        {
            Array.Clear(_buffer);
        }

        _pos = 0;
    }
}
