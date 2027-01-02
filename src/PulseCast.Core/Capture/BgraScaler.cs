using System.Buffers;
using System.Runtime.InteropServices;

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

        ScaleRegion(source, srcW, 0, 0, srcW, srcH, dst, dstW, offX, offY, fitW, fitH);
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
        FitCropRegionInto(source, srcW, 0, 0, srcW, srcH, dst, dstW, dstH);
    }

    /// <summary>Center-crop fit of one region of a larger frame. Callers validate sizes.</summary>
    internal static void FitCropRegionInto(
        ReadOnlySpan<byte> source,
        int stride,
        int left,
        int top,
        int srcW,
        int srcH,
        Span<byte> dst,
        int dstW,
        int dstH)
    {
        var scale = Math.Max(dstW / (double)srcW, dstH / (double)srcH);
        var cropW = Math.Max(1, (int)Math.Round(dstW / scale));
        var cropH = Math.Max(1, (int)Math.Round(dstH / scale));
        cropW = Math.Min(cropW, srcW);
        cropH = Math.Min(cropH, srcH);
        var srcOffX = (srcW - cropW) / 2;
        var srcOffY = (srcH - cropH) / 2;
        ScaleRegion(source, stride, left + srcOffX, top + srcOffY, cropW, cropH, dst, dstW, 0, 0, dstW, dstH);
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

        ScaleRegion(source, srcW, 0, 0, srcW, srcH, dst, dstW, 0, 0, dstW, dstH);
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

    /// <summary>
    /// Whole-pixel nearest-neighbor scale. Column offsets are computed once per call,
    /// and a repeated source row is copied from the row above.
    /// </summary>
    private static void ScaleRegion(
        ReadOnlySpan<byte> source,
        int srcStride,
        int srcLeft,
        int srcTop,
        int srcW,
        int srcH,
        Span<byte> destination,
        int dstStride,
        int dstLeft,
        int dstTop,
        int dstW,
        int dstH)
    {
        var input = MemoryMarshal.Cast<byte, uint>(source);
        var output = MemoryMarshal.Cast<byte, uint>(destination);
        var rented = ArrayPool<int>.Shared.Rent(dstW);
        try
        {
            var columns = rented.AsSpan(0, dstW);
            for (var x = 0; x < dstW; x++)
            {
                columns[x] = Math.Min(srcW - 1, x * srcW / dstW);
            }

            var previous = -1;
            var outStart = dstTop * dstStride + dstLeft;
            for (var y = 0; y < dstH; y++, outStart += dstStride)
            {
                var row = Math.Min(srcH - 1, y * srcH / dstH);
                var target = output.Slice(outStart, dstW);
                if (row == previous)
                {
                    output.Slice(outStart - dstStride, dstW).CopyTo(target);
                    continue;
                }

                previous = row;
                var pixels = input.Slice((srcTop + row) * srcStride + srcLeft, srcW);
                if (srcW == dstW)
                {
                    pixels.CopyTo(target);
                    continue;
                }

                for (var x = 0; x < target.Length; x++)
                {
                    target[x] = pixels[columns[x]];
                }
            }
        }
        finally
        {
            ArrayPool<int>.Shared.Return(rented);
        }
    }
}
