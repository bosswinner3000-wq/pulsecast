using System.Runtime.InteropServices;

namespace PulseCast.App.Capture;

/// <summary>Reference-counted layer frame. Its buffer returns to the pool after the last reader.</summary>
internal sealed class LayerSourceFrame
{
    private Action<byte[]>? _release;
    private int _references = 1;

    public LayerSourceFrame(byte[] bgra, int width, int height, long version, Action<byte[]> release)
    {
        Bgra = bgra;
        Width = width;
        Height = height;
        Version = version;
        _release = release;
    }

    public byte[] Bgra { get; }
    public int Width { get; }
    public int Height { get; }
    public long Version { get; }

    public void Retain() => Interlocked.Increment(ref _references);

    public void KeepBuffer() => Interlocked.Exchange(ref _release, null);

    public void Release()
    {
        if (Interlocked.Decrement(ref _references) == 0)
        {
            Interlocked.Exchange(ref _release, null)?.Invoke(Bgra);
        }
    }
}

/// <summary>
/// Nearest-neighbor scale of one layer for one output lane. Column offsets are
/// computed once per geometry, and scaled pixels are reused until the frame changes.
/// </summary>
internal sealed class LayerScaleCache
{
    private const uint OpaqueAlpha = 0xFF000000;

    private readonly object _gate = new();
    private Geometry _geometry;
    private int[] _columns = Array.Empty<int>();
    private uint[]? _scaled;
    private long _version;
    private int _scaleCount;

    private readonly record struct Geometry(int SourceWidth, int SourceHeight, int Left, int Top, int UsableWidth, int UsableHeight, int Width, int Height);

    /// <summary>Serializes use of this lane's cache. Never taken while holding a layer's source lock.</summary>
    public object Gate => _gate;

    internal int ScaleCount
    {
        get { lock (_gate) { return _scaleCount; } }
    }

    internal bool HoldsPixels
    {
        get { lock (_gate) { return _scaled is not null; } }
    }

    private (string Text, int Width, int Height, byte[] Glyphs)? _text;

    /// <summary>Rendered glyphs, redrawn only when the text or size changes.</summary>
    public byte[] GetText(string text, int width, int height, Func<string, int, int, byte[]> render)
    {
        lock (_gate)
        {
            if (_text is { } held && held.Width == width && held.Height == height && held.Text == text)
            {
                return held.Glyphs;
            }

            var glyphs = render(text, width, height);
            _text = (text, width, height, glyphs);
            return glyphs;
        }
    }

    public void Drop()
    {
        lock (_gate)
        {
            _scaled = null;
            _version = 0;
        }
    }

    /// <summary>Returns opaque scaled pixels, valid only while the caller holds <see cref="Gate"/>.</summary>
    public ReadOnlySpan<uint> GetScaled(LayerSourceFrame frame, int width, int height, float cropLeft, float cropTop, float cropRight, float cropBottom)
    {
        var left = (int)Math.Floor(cropLeft * frame.Width);
        var top = (int)Math.Floor(cropTop * frame.Height);
        var right = (int)Math.Floor(cropRight * frame.Width);
        var bottom = (int)Math.Floor(cropBottom * frame.Height);
        var geometry = new Geometry(
            frame.Width,
            frame.Height,
            left,
            top,
            Math.Max(1, frame.Width - left - right),
            Math.Max(1, frame.Height - top - bottom),
            width,
            height);

        var count = checked(width * height);
        if (_scaled is not null && geometry == _geometry)
        {
            if (_version == frame.Version)
            {
                return _scaled.AsSpan(0, count);
            }
        }
        else
        {
            _version = 0;
            if (_columns.Length < width)
            {
                _columns = new int[width];
            }

            for (var x = 0; x < width; x++)
            {
                _columns[x] = left + Math.Min(geometry.UsableWidth - 1, x * geometry.UsableWidth / width);
            }

            if (_scaled is null || _scaled.Length < count)
            {
                _scaled = new uint[count];
            }

            _geometry = geometry;
        }

        _version = 0;
        var source = MemoryMarshal.Cast<byte, uint>(frame.Bgra.AsSpan());
        var scaled = _scaled.AsSpan(0, count);
        var columns = _columns.AsSpan(0, width);
        var previousRow = -1;
        for (var y = 0; y < height; y++)
        {
            var row = top + Math.Min(geometry.UsableHeight - 1, y * geometry.UsableHeight / height);
            var output = scaled.Slice(y * width, width);
            if (row == previousRow)
            {
                scaled.Slice((y - 1) * width, width).CopyTo(output);
                continue;
            }

            var input = source.Slice(row * frame.Width);
            for (var x = 0; x < columns.Length; x++)
            {
                output[x] = input[columns[x]] | OpaqueAlpha;
            }

            previousRow = row;
        }

        _version = frame.Version;
        _scaleCount++;
        return scaled;
    }
}
