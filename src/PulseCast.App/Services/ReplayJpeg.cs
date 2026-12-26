using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace PulseCast.App.Services;

/// <summary>JPEG helpers so the replay ring stores compressed frames, not raw BGRA.</summary>
internal static class ReplayJpeg
{
    public const int MaxEdge = 1280;
    public const long Quality = 60L;

    public static byte[] EncodeBgra(ReadOnlySpan<byte> bgra, int width, int height)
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

        var scale = 1.0;
        var longest = Math.Max(width, height);
        if (longest > MaxEdge)
        {
            scale = MaxEdge / (double)longest;
        }

        var outW = Math.Max(2, ((int)Math.Round(width * scale)) & ~1);
        var outH = Math.Max(2, ((int)Math.Round(height * scale)) & ~1);

        using var source = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        var data = source.LockBits(
            new Rectangle(0, 0, width, height),
            ImageLockMode.WriteOnly,
            PixelFormat.Format32bppArgb);
        try
        {
            var dest = new byte[Math.Abs(data.Stride) * height];
            for (var y = 0; y < height; y++)
            {
                bgra.Slice(y * width * 4, width * 4).CopyTo(dest.AsSpan(y * Math.Abs(data.Stride), width * 4));
            }

            Marshal.Copy(dest, 0, data.Scan0, dest.Length);
        }
        finally
        {
            source.UnlockBits(data);
        }

        using var scaled = outW == width && outH == height
            ? (Bitmap)source.Clone()
            : new Bitmap(source, outW, outH);

        using var stream = new MemoryStream();
        var codec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
        using var encoderParams = new EncoderParameters(1);
        encoderParams.Param[0] = new EncoderParameter(Encoder.Quality, Quality);
        scaled.Save(stream, codec, encoderParams);
        return stream.ToArray();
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
