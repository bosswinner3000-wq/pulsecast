namespace PulseCast.App.Capture;

/// <summary>CPU-resident BGRA frame owned by the capture pipeline.</summary>
public sealed class VideoFrameSample : IDisposable
{
    private byte[]? _bgra;
    private bool _disposed;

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
        if (OwnsBuffer)
        {
            _bgra = null;
        }
    }
}
