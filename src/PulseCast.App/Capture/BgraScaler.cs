namespace PulseCast.App.Capture;

/// <summary>Nearest-neighbor BGRA fit into a fixed output size (letterbox with black bars).</summary>
public static class BgraScaler
{
    public static byte[] FitLetterbox(ReadOnlySpan<byte> source, int srcW, int srcH, int dstW, int dstH)
    {
        var dst = Allocate(dstW, dstH);
        FitLetterboxInto(source, srcW, srcH, dst, dstW, dstH);
        return dst;
    }

    public static byte[] FitCrop(ReadOnlySpan<byte> source, int srcW, int srcH, int dstW, int dstH)
    {
        var dst = Allocate(dstW, dstH);
        FitCropInto(source, srcW, srcH, dst, dstW, dstH);
        return dst;
    }

    public static byte[] FitScale(ReadOnlySpan<byte> source, int srcW, int srcH, int dstW, int dstH)
    {
        var dst = Allocate(dstW, dstH);
        FitScaleInto(source, srcW, srcH, dst, dstW, dstH);
        return dst;
    }

    private static byte[] Allocate(int dstW, int dstH)
    {
        if (dstW <= 0 || dstH <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(dstW));
        }

        return new byte[checked(dstW * dstH * 4)];
    }

    internal static void FitLetterboxInto(
        ReadOnlySpan<byte> source,
        int srcW,
        int srcH,
        Span<byte> destination,
        int dstW,
        int dstH)
    {
        var dst = Prepare(source, srcW, srcH, destination, dstW, dstH);
        if (srcW == dstW && srcH == dstH)
        {
            source.Slice(0, dst.Length).CopyTo(dst);
            return;
        }

        dst.Clear();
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
                CopyPixel(source, srcY * srcW + srcX, dst, (offY + y) * dstW + (offX + x));
            }
        }
    }

    internal static void FitCropInto(
        ReadOnlySpan<byte> source,
        int srcW,
        int srcH,
        Span<byte> destination,
        int dstW,
        int dstH)
    {
        var dst = Prepare(source, srcW, srcH, destination, dstW, dstH);
        var scale = Math.Max(dstW / (double)srcW, dstH / (double)srcH);
        var cropW = Math.Max(1, (int)Math.Round(dstW / scale));
        var cropH = Math.Max(1, (int)Math.Round(dstH / scale));
        cropW = Math.Min(cropW, srcW);
        cropH = Math.Min(cropH, srcH);
        var srcOffX = (srcW - cropW) / 2;
        var srcOffY = (srcH - cropH) / 2;

        for (var y = 0; y < dstH; y++)
        {
            var srcY = srcOffY + Math.Min(cropH - 1, y * cropH / dstH);
            for (var x = 0; x < dstW; x++)
            {
                var srcX = srcOffX + Math.Min(cropW - 1, x * cropW / dstW);
                CopyPixel(source, srcY * srcW + srcX, dst, y * dstW + x);
            }
        }
    }

    internal static void FitScaleInto(
        ReadOnlySpan<byte> source,
        int srcW,
        int srcH,
        Span<byte> destination,
        int dstW,
        int dstH)
    {
        var dst = Prepare(source, srcW, srcH, destination, dstW, dstH);
        if (srcW == dstW && srcH == dstH)
        {
            source.Slice(0, dst.Length).CopyTo(dst);
            return;
        }

        for (var y = 0; y < dstH; y++)
        {
            var srcY = Math.Min(srcH - 1, y * srcH / dstH);
            for (var x = 0; x < dstW; x++)
            {
                var srcX = Math.Min(srcW - 1, x * srcW / dstW);
                CopyPixel(source, srcY * srcW + srcX, dst, y * dstW + x);
            }
        }
    }

    public static int EvenFloor(int value) => value < 2 ? 2 : value & ~1;

    private static Span<byte> Prepare(
        ReadOnlySpan<byte> source,
        int srcW,
        int srcH,
        Span<byte> destination,
        int dstW,
        int dstH)
    {
        if (srcW <= 0 || srcH <= 0 || dstW <= 0 || dstH <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(srcW));
        }

        var srcBytes = checked(srcW * srcH * 4);
        var dstBytes = checked(dstW * dstH * 4);
        if (source.Length < srcBytes)
        {
            throw new ArgumentException("Source shorter than srcW*srcH*4.", nameof(source));
        }

        if (destination.Length < dstBytes)
        {
            throw new ArgumentException("Destination shorter than dstW*dstH*4.", nameof(destination));
        }

        return destination.Slice(0, dstBytes);
    }

    private static void CopyPixel(ReadOnlySpan<byte> source, int srcPixel, Span<byte> destination, int dstPixel)
    {
        var si = srcPixel * 4;
        var di = dstPixel * 4;
        destination[di] = source[si];
        destination[di + 1] = source[si + 1];
        destination[di + 2] = source[si + 2];
        destination[di + 3] = source[si + 3];
    }
}
