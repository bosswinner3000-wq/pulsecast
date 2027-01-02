using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace PulseCast.App.Services;

/// <summary>JPEG helpers so the replay ring stores compressed frames, not raw BGRA.</summary>
internal static class ReplayJpeg
{
    public const int MaxEdge = 1280;
    public const long Quality = 60L;

    public static byte[] EncodeBgra(ReadOnlySpan<byte> bgra, int width, int height)
    {
        using var encoder = new ReplayJpegEncoder();
        return encoder.Encode(bgra, width, height);
    }

    public static byte[] SolidBgra(int width, int height, byte b, byte g, byte r)
    {
        var pixels = new byte[checked(width * height * 4)];
        for (var i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = b;
            pixels[i + 1] = g;
            pixels[i + 2] = r;
            pixels[i + 3] = 255;
        }

        return pixels;
    }
}

/// <summary>
/// Downscales BGRA with a bilinear filter straight into a reused bitmap and encodes it.
/// Not thread-safe: one caller at a time.
/// </summary>
internal sealed class ReplayJpegEncoder : IDisposable
{
    private static readonly ImageCodecInfo Codec =
        ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);

    private readonly MemoryStream _stream = new(256 * 1024);
    private readonly EncoderParameters _parameters = new(1);
    private Bitmap? _bitmap;
    private int _width;
    private int _height;
    private int[] _x0 = [];
    private int[] _x1 = [];
    private int[] _xWeight = [];
    private int[] _y0 = [];
    private int[] _y1 = [];
    private int[] _yWeight = [];
    private uint[] _mixedRow = [];

    public ReplayJpegEncoder()
    {
        _parameters.Param[0] = new EncoderParameter(Encoder.Quality, ReplayJpeg.Quality);
    }

    public byte[] Encode(ReadOnlySpan<byte> bgra, int width, int height)
    {
        if (width <= 0 || height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width));
        }

        var expected = checked(width * height * 4);
        if (bgra.Length < expected)
        {
            throw new ArgumentException("BGRA buffer shorter than width*height*4.", nameof(bgra));
        }

        if (_bitmap is null || width != _width || height != _height)
        {
            Configure(width, height);
        }

        var bitmap = _bitmap!;
        var data = bitmap.LockBits(
            new Rectangle(0, 0, bitmap.Width, bitmap.Height),
            ImageLockMode.WriteOnly,
            PixelFormat.Format32bppRgb);
        try
        {
            Fill(MemoryMarshal.Cast<byte, uint>(bgra[..expected]), data);
        }
        finally
        {
            bitmap.UnlockBits(data);
        }

        _stream.SetLength(0);
        bitmap.Save(_stream, Codec, _parameters);
        return _stream.ToArray();
    }

    public void Dispose()
    {
        _bitmap?.Dispose();
        _bitmap = null;
        _parameters.Dispose();
        _stream.Dispose();
    }

    private void Configure(int width, int height)
    {
        var longest = Math.Max(width, height);
        var scale = longest > ReplayJpeg.MaxEdge ? ReplayJpeg.MaxEdge / (double)longest : 1.0;
        var outW = Math.Max(2, ((int)Math.Round(width * scale)) & ~1);
        var outH = Math.Max(2, ((int)Math.Round(height * scale)) & ~1);

        _bitmap?.Dispose();
        _bitmap = null;
        _bitmap = new Bitmap(outW, outH, PixelFormat.Format32bppRgb);
        _width = width;
        _height = height;
        _mixedRow = new uint[width];
        BuildTaps(width, outW, 1, out _x0, out _x1, out _xWeight);
        BuildTaps(height, outH, width, out _y0, out _y1, out _yWeight);
    }

    private static void BuildTaps(int source, int target, int stride, out int[] first, out int[] second, out int[] weight)
    {
        first = new int[target];
        second = new int[target];
        weight = new int[target];
        for (var i = 0; i < target; i++)
        {
            var position = Math.Clamp((i + 0.5) * source / target - 0.5, 0, source - 1);
            var index = (int)position;
            first[i] = index * stride;
            second[i] = Math.Min(index + 1, source - 1) * stride;
            weight[i] = (int)Math.Round((position - index) * 256);
        }
    }

    private unsafe void Fill(ReadOnlySpan<uint> source, BitmapData data)
    {
        var outW = data.Width;
        var outH = data.Height;
        var start = (byte*)data.Scan0;
        if (outW == _width && outH == _height)
        {
            for (var y = 0; y < outH; y++)
            {
                source.Slice(y * outW, outW).CopyTo(new Span<uint>(start + (long)y * data.Stride, outW));
            }

            return;
        }

        // Every tap lies inside a _width by _height frame, and the caller checked that length.
        fixed (uint* pixels = source, mixed = _mixedRow)
        fixed (int* x0s = _x0, x1s = _x1, xws = _xWeight)
        {
            for (var y = 0; y < outH; y++)
            {
                BlendRows(pixels + _y0[y], pixels + _y1[y], mixed, _width, (uint)_yWeight[y]);
                var row = (uint*)(start + (long)y * data.Stride);
                for (var x = 0; x < outW; x++)
                {
                    row[x] = Blend(mixed[x0s[x]], mixed[x1s[x]], (uint)xws[x]);
                }
            }
        }
    }

    private static unsafe void BlendRows(uint* a, uint* b, uint* result, int count, uint weight)
    {
        var i = 0;
        if (Vector128.IsHardwareAccelerated)
        {
            var wb = Vector128.Create((ushort)weight);
            var wa = Vector128.Create((ushort)(256 - weight));
            for (; i <= count - 4; i += 4)
            {
                var (a0, a1) = Vector128.Widen(Vector128.Load((byte*)(a + i)));
                var (b0, b1) = Vector128.Widen(Vector128.Load((byte*)(b + i)));
                Vector128.Narrow((a0 * wa + b0 * wb) >> 8, (a1 * wa + b1 * wb) >> 8).Store((byte*)(result + i));
            }
        }

        for (; i < count; i++)
        {
            result[i] = Blend(a[i], b[i], weight);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint Blend(uint a, uint b, uint weight)
    {
        var inverse = 256 - weight;
        var rb = (((a & 0x00FF00FF) * inverse) + ((b & 0x00FF00FF) * weight)) >> 8;
        var ag = ((((a >> 8) & 0x00FF00FF) * inverse) + (((b >> 8) & 0x00FF00FF) * weight));
        return (rb & 0x00FF00FF) | (ag & 0xFF00FF00);
    }
}
