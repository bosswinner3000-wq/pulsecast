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

    public static int PixelIndex(int width, int x, int y) => (y * width + x) * 4;

    public static (byte B, byte G, byte R, byte A) Pixel(byte[] bgra, int width, int x, int y)
    {
        var i = PixelIndex(width, x, y);
        return (bgra[i], bgra[i + 1], bgra[i + 2], bgra[i + 3]);
    }
}
