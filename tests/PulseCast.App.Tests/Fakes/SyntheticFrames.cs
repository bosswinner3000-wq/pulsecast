namespace PulseCast.App.Tests.Fakes;

internal static class SyntheticFrames
{
    public static byte[] Solid(int width, int height, byte b, byte g, byte r, byte a = 255)
    {
        var buf = new byte[checked(width * height * 4)];
        for (var i = 0; i < buf.Length; i += 4)
        {
            buf[i] = b;
            buf[i + 1] = g;
            buf[i + 2] = r;
            buf[i + 3] = a;
        }

        return buf;
    }

    /// <summary>
    /// Deterministic patterned BGRA so preview-vs-pipe and crop checks can compare
    /// unique pixels instead of a single solid color.
    /// </summary>
    public static byte[] Patterned(int width, int height)
    {
        var buf = new byte[checked(width * height * 4)];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var i = PixelIndex(width, x, y);
                buf[i] = (byte)(x * 17 + y * 3);
                buf[i + 1] = (byte)(y * 13 + x * 5);
                buf[i + 2] = (byte)(x ^ y);
                buf[i + 3] = 255;
            }
        }

        return buf;
    }

    public static byte[] SplitHorizontal(int width, int height, byte leftB, byte rightB)
    {
        var buf = new byte[checked(width * height * 4)];
        var mid = width / 2;
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var i = PixelIndex(width, x, y);
                buf[i] = x < mid ? leftB : rightB;
                buf[i + 1] = 0;
                buf[i + 2] = 0;
                buf[i + 3] = 255;
            }
        }

        return buf;
    }

    public static int PixelIndex(int width, int x, int y) => (y * width + x) * 4;

    /// <summary>
    /// Last pixel inside a normalized layer rect, using the same rounding as
    /// <c>LayerOverlayCompositor</c>. Screen-and-camera PiP on 8×8 does not
    /// cover the canvas corner at (7,7).
    /// </summary>
    public static int LastPixelInsideLayer(int canvasWidth, int canvasHeight, float x, float y, float width, float height)
    {
        var destX = (int)Math.Round(x * canvasWidth);
        var destY = (int)Math.Round(y * canvasHeight);
        var destW = Math.Max(1, (int)Math.Round(width * canvasWidth));
        var destH = Math.Max(1, (int)Math.Round(height * canvasHeight));
        destX = Math.Clamp(destX, 0, Math.Max(0, canvasWidth - 1));
        destY = Math.Clamp(destY, 0, Math.Max(0, canvasHeight - 1));
        if (destX + destW > canvasWidth)
        {
            destW = canvasWidth - destX;
        }

        if (destY + destH > canvasHeight)
        {
            destH = canvasHeight - destY;
        }

        var sampleX = destX + Math.Max(0, destW - 1);
        var sampleY = destY + Math.Max(0, destH - 1);
        return PixelIndex(canvasWidth, sampleX, sampleY);
    }

    public static (byte B, byte G, byte R, byte A) Pixel(byte[] bgra, int width, int x, int y)
    {
        var i = PixelIndex(width, x, y);
        return (bgra[i], bgra[i + 1], bgra[i + 2], bgra[i + 3]);
    }
}
