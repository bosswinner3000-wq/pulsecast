namespace PulseCast.App.Capture;

/// <summary>
/// Bounded FIFO for one source's s16 stereo PCM. After silence it holds a short cushion
/// so uneven packet arrival does not open gaps, and it trims a backlog that persists.
/// </summary>
internal sealed class AudioSourceBuffer
{
    public const int QuantumBytes = CaptureSession.MixQuantumBytes;
    /// <summary>Audio held before playback starts or resumes (20 ms).</summary>
    public const int CushionQuanta = 2;
    public const int CapacityQuanta = 40;
    /// <summary>Window over which the lowest fill level is watched (2 s).</summary>
    public const int TrimWindowQuanta = 200;
    /// <summary>Leftover audio tolerated throughout a whole window before trimming (40 ms).</summary>
    public const int MaxStandingQuanta = 4;

    private readonly byte[] _buffer = new byte[CapacityQuanta * QuantumBytes];
    private int _count;
    private bool _playing;
    private int _waited;
    private int _windowQuanta;
    private int _windowMin = int.MaxValue;

    public int BufferedBytes => _count;

    /// <summary>Appends PCM, dropping the oldest audio on overflow. Returns the bytes dropped.</summary>
    public int Write(ReadOnlySpan<byte> pcm)
    {
        pcm = pcm[..(pcm.Length - pcm.Length % 4)];
        var dropped = 0;
        if (pcm.Length > _buffer.Length)
        {
            dropped = _count + pcm.Length - _buffer.Length;
            pcm = pcm[^_buffer.Length..];
            _count = 0;
        }
        else if (_count + pcm.Length > _buffer.Length)
        {
            dropped = _count + pcm.Length - _buffer.Length;
            Discard(dropped);
        }

        pcm.CopyTo(_buffer.AsSpan(_count));
        _count += pcm.Length;
        return dropped;
    }

    /// <summary>Fills one quantum, padding with silence when this source has too little.</summary>
    public byte[] Read()
    {
        var quantum = new byte[QuantumBytes];
        if (!_playing)
        {
            if (_count == 0)
            {
                return quantum;
            }

            // A short burst that never fills the cushion is still released on time.
            if (_count < CushionQuanta * QuantumBytes && ++_waited < CushionQuanta)
            {
                return quantum;
            }

            _playing = true;
            _waited = 0;
            ResetWindow();
        }

        var take = Math.Min(_count, QuantumBytes);
        _buffer.AsSpan(0, take).CopyTo(quantum);
        Discard(take);
        if (take < QuantumBytes)
        {
            _playing = false;
        }

        return quantum;
    }

    /// <summary>
    /// Call once per batch of reads. Trims audio that stayed buffered for a whole window,
    /// which bounds latency from clock drift or a late burst. Returns the bytes dropped.
    /// </summary>
    public int TrimStanding(int quantaRead)
    {
        if (!_playing || quantaRead <= 0)
        {
            return 0;
        }

        _windowMin = Math.Min(_windowMin, _count);
        _windowQuanta += quantaRead;
        if (_windowQuanta < TrimWindowQuanta)
        {
            return 0;
        }

        var excess = _windowMin > MaxStandingQuanta * QuantumBytes
            ? _windowMin - CushionQuanta * QuantumBytes
            : 0;
        Discard(excess);
        ResetWindow();
        return excess;
    }

    public void Clear()
    {
        Array.Clear(_buffer, 0, _count);
        _count = 0;
        _playing = false;
        _waited = 0;
        ResetWindow();
    }

    private void Discard(int bytes)
    {
        _count -= bytes;
        Buffer.BlockCopy(_buffer, bytes, _buffer, 0, _count);
    }

    private void ResetWindow()
    {
        _windowQuanta = 0;
        _windowMin = int.MaxValue;
    }
}
