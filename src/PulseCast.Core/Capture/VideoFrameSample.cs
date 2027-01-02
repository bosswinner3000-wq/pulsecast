namespace PulseCast.App.Capture;

/// <summary>CPU-resident BGRA frame owned by the capture pipeline.</summary>
public sealed class VideoFrameSample : IDisposable
{
    private byte[]? _bgra;
    private bool _disposed;
    private Action<byte[]>? _release;

    public VideoFrameSample(int width, int height, long timestamp100Ns, int generation, byte[] bgra, bool ownsBuffer = true)
    {
        if (width <= 0 || height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "Frame dimensions must be positive.");
        }

        ArgumentNullException.ThrowIfNull(bgra);
        var expected = checked(width * height * 4);
        if (bgra.Length < expected)
        {
            throw new ArgumentException($"BGRA buffer length {bgra.Length} is smaller than {expected}.", nameof(bgra));
        }

        Width = width;
        Height = height;
        Timestamp100Ns = timestamp100Ns;
        Generation = generation;
        _bgra = bgra;
        OwnsBuffer = ownsBuffer;
        ByteLength = expected;
    }

    /// <summary>Returns the buffer to its pool when this sample is disposed.</summary>
    internal void ReleaseOnDispose(Action<byte[]> release) => _release = release;

    /// <summary>
    /// Moves a pooled buffer out of this sample. The caller becomes responsible for
    /// returning it. Fails for buffers the producer may still be writing.
    /// </summary>
    internal bool TryDetachPooledBuffer(out byte[] buffer, out Action<byte[]> release)
    {
        if (_disposed || _release is null || _bgra is null || _bgra.Length != ByteLength)
        {
            buffer = Array.Empty<byte>();
            release = static _ => { };
            return false;
        }

        buffer = _bgra;
        release = _release;
        _bgra = null;
        _release = null;
        _disposed = true;
        return true;
    }

    public int Width { get; }
    public int Height { get; }
    public long Timestamp100Ns { get; }
    public int Generation { get; }
    public int ByteLength { get; }
    public bool OwnsBuffer { get; }

    public ReadOnlySpan<byte> Bgra
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _bgra!.AsSpan(0, ByteLength);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_release is not null && _bgra is not null)
        {
            var release = _release;
            var buffer = _bgra;
            _release = null;
            _bgra = null;
            release(buffer);
            return;
        }

        if (OwnsBuffer)
        {
            _bgra = null;
        }
    }
}
