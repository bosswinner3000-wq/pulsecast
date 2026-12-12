namespace PulseCast.App.Capture;

/// <summary>Nearest-neighbor BGRA fit into a fixed output size (letterbox with black bars).</summary>
public static class BgraScaler
{
    public static byte[] FitLetterbox(ReadOnlySpan<byte> source, int srcW, int srcH, int dstW, int dstH)
    {
        if (srcW <= 0 || srcH <= 0 || dstW <= 0 || dstH <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(srcW));
        }

        if (srcW == dstW && srcH == dstH && source.Length >= srcW * srcH * 4)
        {
            return source.Slice(0, srcW * srcH * 4).ToArray();
        }

        var dst = new byte[checked(dstW * dstH * 4)];
        var scale = Math.Min(dstW / (double)srcW, dstH / (double)srcH);
        var fitW = Math.Max(1, (int)Math.Round(srcW * scale));
        var fitH = Math.Max(1, (int)Math.Round(srcH * scale));
        var offX = (dstW - fitW) / 2;
        var offY = (dstH - fitH) / 2;

        for (var y = 0; y < fitH; y++)
        {
            var srcY = Math.Min(srcH - 1, y * srcH / fitH);
            for (var x = 0; x < fitW; x++)
            {
                var srcX = Math.Min(srcW - 1, x * srcW / fitW);
                var si = (srcY * srcW + srcX) * 4;
                var di = ((offY + y) * dstW + (offX + x)) * 4;
                dst[di] = source[si];
                dst[di + 1] = source[si + 1];
                dst[di + 2] = source[si + 2];
                dst[di + 3] = source[si + 3];
            }
        }

        return dst;
    }

    public static int EvenFloor(int value) => value < 2 ? 2 : value & ~1;
}
