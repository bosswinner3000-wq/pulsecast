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

    /// <summary>Center-crop then scale to fill the destination (no bars; may crop edges).</summary>
    public static byte[] FitCrop(ReadOnlySpan<byte> source, int srcW, int srcH, int dstW, int dstH)
    {
        if (srcW <= 0 || srcH <= 0 || dstW <= 0 || dstH <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(srcW));
        }

        var scale = Math.Max(dstW / (double)srcW, dstH / (double)srcH);
        var cropW = Math.Max(1, (int)Math.Round(dstW / scale));
        var cropH = Math.Max(1, (int)Math.Round(dstH / scale));
        cropW = Math.Min(cropW, srcW);
        cropH = Math.Min(cropH, srcH);
        var srcOffX = (srcW - cropW) / 2;
        var srcOffY = (srcH - cropH) / 2;

        var dst = new byte[checked(dstW * dstH * 4)];
        for (var y = 0; y < dstH; y++)
        {
            var srcY = srcOffY + Math.Min(cropH - 1, y * cropH / dstH);
            for (var x = 0; x < dstW; x++)
            {
                var srcX = srcOffX + Math.Min(cropW - 1, x * cropW / dstW);
                var si = (srcY * srcW + srcX) * 4;
                var di = (y * dstW + x) * 4;
                dst[di] = source[si];
                dst[di + 1] = source[si + 1];
                dst[di + 2] = source[si + 2];
                dst[di + 3] = source[si + 3];
            }
        }

        return dst;
    }

    /// <summary>Stretch source to exactly fill destination (may distort aspect).</summary>
    public static byte[] FitScale(ReadOnlySpan<byte> source, int srcW, int srcH, int dstW, int dstH)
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
        for (var y = 0; y < dstH; y++)
        {
            var srcY = Math.Min(srcH - 1, y * srcH / dstH);
            for (var x = 0; x < dstW; x++)
            {
                var srcX = Math.Min(srcW - 1, x * srcW / dstW);
                var si = (srcY * srcW + srcX) * 4;
                var di = (y * dstW + x) * 4;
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
