using System.Diagnostics;

namespace PulseCast.App.Capture;

/// <summary>
/// Builds the portrait canvas from the landscape base frame plus the same layer
/// sources at vertical placements. Extra CPU work; load is counted in telemetry.
/// </summary>
public static class VerticalCanvasCompositor
{
    public static byte[] Compose(
        ReadOnlySpan<byte> landscapeBaseBgra,
        int landscapeWidth,
        int landscapeHeight,
        PreviewLayerGraph layers,
        VerticalCanvas canvas,
        PipelineTelemetry? telemetry = null)
        => Compose(landscapeBaseBgra, landscapeWidth, landscapeHeight, layers, canvas, telemetry, force: false);

    /// <param name="force">Compose even when the preview toggle has turned the canvas off.</param>
    internal static byte[] Compose(
        ReadOnlySpan<byte> landscapeBaseBgra,
        int landscapeWidth,
        int landscapeHeight,
        PreviewLayerGraph layers,
        VerticalCanvas canvas,
        PipelineTelemetry? telemetry,
        bool force)
    {
        ArgumentNullException.ThrowIfNull(layers);
        ArgumentNullException.ThrowIfNull(canvas);

        if (!canvas.Enabled && !force)
        {
            return Array.Empty<byte>();
        }

        if (landscapeWidth <= 0 || landscapeHeight <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(landscapeWidth));
        }

        var expected = checked(landscapeWidth * landscapeHeight * 4);
        if (landscapeBaseBgra.Length < expected)
        {
            throw new ArgumentException("BGRA buffer shorter than width*height*4.", nameof(landscapeBaseBgra));
        }

        var clock = Stopwatch.StartNew();
        var cropped = CropLandscape(landscapeBaseBgra, landscapeWidth, landscapeHeight, canvas);
        var portrait = BgraScaler.FitCrop(cropped.Buffer, cropped.Width, cropped.Height, canvas.Width, canvas.Height);
        LayerOverlayCompositor.ApplyWithPlacements(portrait, canvas.Width, canvas.Height, layers, canvas);
        clock.Stop();
        telemetry?.RecordVerticalCanvas(clock.Elapsed);
        return portrait;
    }

    private static (byte[] Buffer, int Width, int Height) CropLandscape(
        ReadOnlySpan<byte> source,
        int srcW,
        int srcH,
        VerticalCanvas canvas)
    {
        canvas.CopyCrop(out var cropLeft, out var cropTop, out var cropRight, out var cropBottom);
        var left = (int)Math.Floor(cropLeft * srcW);
        var top = (int)Math.Floor(cropTop * srcH);
        var right = (int)Math.Floor(cropRight * srcW);
        var bottom = (int)Math.Floor(cropBottom * srcH);
        left = Math.Clamp(left, 0, Math.Max(0, srcW - 1));
        top = Math.Clamp(top, 0, Math.Max(0, srcH - 1));
        right = Math.Clamp(right, 0, Math.Max(0, srcW - left - 1));
        bottom = Math.Clamp(bottom, 0, Math.Max(0, srcH - top - 1));
        var width = Math.Max(1, srcW - left - right);
        var height = Math.Max(1, srcH - top - bottom);
        width = BgraScaler.EvenFloor(width);
        height = BgraScaler.EvenFloor(height);
        if (width <= 0)
        {
            width = 2;
        }

        if (height <= 0)
        {
            height = 2;
        }

        if (left + width > srcW)
        {
            left = Math.Max(0, srcW - width);
        }

        if (top + height > srcH)
        {
            top = Math.Max(0, srcH - height);
        }

        if (left == 0 && top == 0 && width == srcW && height == srcH)
        {
            return (source.Slice(0, srcW * srcH * 4).ToArray(), srcW, srcH);
        }

        var buf = new byte[checked(width * height * 4)];
        for (var y = 0; y < height; y++)
        {
            var srcRow = ((top + y) * srcW + left) * 4;
            var dstRow = y * width * 4;
            source.Slice(srcRow, width * 4).CopyTo(buf.AsSpan(dstRow, width * 4));
        }

        return (buf, width, height);
    }
}
