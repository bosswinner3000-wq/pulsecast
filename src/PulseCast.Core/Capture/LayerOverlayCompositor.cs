using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace PulseCast.App.Capture;

/// <summary>
/// CPU BGRA overlay pass after the base screen letterbox/crop/scale. Same canvas
/// feeds the encode pipe and the honest preview. Camera / phone / capture-card layers
/// blit live frames when a source is present, otherwise stub colors.
/// </summary>
public static class LayerOverlayCompositor
{
    public static void Apply(byte[] canvas, int canvasWidth, int canvasHeight, PreviewLayerGraph graph)
    {
        if (canvas is null)
        {
            throw new ArgumentNullException(nameof(canvas));
        }

        if (graph is null)
        {
            throw new ArgumentNullException(nameof(graph));
        }

        if (canvasWidth <= 0 || canvasHeight <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(canvasWidth));
        }

        var layers = graph.SnapshotVisiblePaint();
        foreach (var paint in layers)
        {
            BlitLayer(
                canvas,
                canvasWidth,
                canvasHeight,
                paint.Layer,
                paint.X,
                paint.Y,
                paint.Width,
                paint.Height,
                paint.Opacity,
                paint.CropLeft,
                paint.CropTop,
                paint.CropRight,
                paint.CropBottom,
                paint.Layer.LandscapeScale);
        }
    }

    /// <summary>
    /// Applies the same layer sources using portrait placements from
    /// <paramref name="vertical"/> (Milestone 2.3).
    /// </summary>
    public static void ApplyWithPlacements(
        byte[] canvas,
        int canvasWidth,
        int canvasHeight,
        PreviewLayerGraph graph,
        VerticalCanvas vertical)
    {
        if (canvas is null)
        {
            throw new ArgumentNullException(nameof(canvas));
        }

        if (graph is null)
        {
            throw new ArgumentNullException(nameof(graph));
        }

        if (vertical is null)
        {
            throw new ArgumentNullException(nameof(vertical));
        }

        if (canvasWidth <= 0 || canvasHeight <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(canvasWidth));
        }

        var layers = graph.SnapshotVisiblePaint();
        foreach (var paint in layers)
        {
            var placement = vertical.EnsurePlacement(paint.Layer);
            BlitLayer(
                canvas,
                canvasWidth,
                canvasHeight,
                paint.Layer,
                placement.X,
                placement.Y,
                placement.Width,
                placement.Height,
                paint.Opacity,
                placement.CropLeft,
                placement.CropTop,
                placement.CropRight,
                placement.CropBottom,
                paint.Layer.VerticalScale);
        }
    }

    private static void BlitLayer(
        byte[] canvas,
        int canvasWidth,
        int canvasHeight,
        PreviewLayer layer,
        float x,
        float y,
        float width,
        float height,
        float opacity,
        float cropLeft,
        float cropTop,
        float cropRight,
        float cropBottom,
        LayerScaleCache cache)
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

        if (destW <= 0 || destH <= 0)
        {
            return;
        }

        opacity = Math.Clamp(opacity, 0f, 1f);
        if (opacity <= 0f)
        {
            return;
        }

        if (layer.Image is not null)
        {
            var pictures = ReferenceEquals(cache, layer.VerticalScale) ? layer.VerticalPicture : layer.LandscapePicture;
            BlitPicture(canvas, canvasWidth, destX, destY, destW, destH, layer, opacity, cropLeft, cropTop, cropRight, cropBottom, pictures);
            return;
        }

        switch (layer.Kind)
        {
            case PreviewLayerKind.CameraStub:
            case PreviewLayerKind.PhoneStub:
            case PreviewLayerKind.CaptureCardStub:
            case PreviewLayerKind.VirtualCameraStub:
            case PreviewLayerKind.Image:
                if (layer.Kind != PreviewLayerKind.Image
                    && !layer.HasLiveCapture)
                {
                    BlitSolid(canvas, canvasWidth, destX, destY, destW, destH, layer.StubB, layer.StubG, layer.StubR, opacity);
                    break;
                }

                BlitImage(
                    canvas,
                    canvasWidth,
                    destX,
                    destY,
                    destW,
                    destH,
                    layer,
                    opacity,
                    cropLeft,
                    cropTop,
                    cropRight,
                    cropBottom,
                    cache);
                break;
            case PreviewLayerKind.Text:
                BlitText(canvas, canvasWidth, destX, destY, destW, destH, layer, opacity);
                break;
        }
    }

    private static void BlitImage(
        byte[] canvas,
        int canvasWidth,
        int destX,
        int destY,
        int destW,
        int destH,
        PreviewLayer layer,
        float opacity,
        float cropLeft,
        float cropTop,
        float cropRight,
        float cropBottom,
        LayerScaleCache cache)
    {
        // Acquiring inside the cache lock means a concurrent ClearSource either hides
        // the frame here or drops this cache after the blit.
        lock (cache.Gate)
        {
            var frame = layer.AcquireSource();
            if (frame is null)
            {
                BlitSolid(canvas, canvasWidth, destX, destY, destW, destH, 32, 140, 210, opacity);
                return;
            }

            ReadOnlySpan<uint> scaled;
            try
            {
                scaled = cache.GetScaled(frame, destW, destH, cropLeft, cropTop, cropRight, cropBottom);
            }
            finally
            {
                frame.Release();
            }

            var rowBytes = destW * 4;
            var bytes = MemoryMarshal.AsBytes(scaled);
            for (var y = 0; y < destH; y++)
            {
                var di = ((destY + y) * canvasWidth + destX) * 4;
                var row = bytes.Slice(y * rowBytes, rowBytes);
                if (opacity >= 0.999f)
                {
                    row.CopyTo(canvas.AsSpan(di, rowBytes));
                    continue;
                }

                for (var si = 0; si < rowBytes; si += 4, di += 4)
                {
                    BlendPixel(canvas, di, row[si], row[si + 1], row[si + 2], opacity);
                }
            }
        }
    }

    /// <summary>Blends a premultiplied picture over the canvas. A picture that failed to load draws nothing.</summary>
    private static void BlitPicture(
        byte[] canvas, int canvasWidth, int destX, int destY, int destW, int destH, PreviewLayer layer, float opacity,
        float cropLeft, float cropTop, float cropRight, float cropBottom, LayerPictureCache cache)
    {
        lock (cache.Gate)
        {
            if (layer.Image?.Picture is not { } picture) return;
            var src = cache.GetScaled(picture, destW, destH, cropLeft, cropTop, cropRight, cropBottom);
            int w = cache.Width, h = cache.Height;
            destX += (destW - w) / 2;
            destY += (destH - h) / 2;
            var fade = (int)Math.Round(opacity * 256);
            var si = 0;
            for (var y = 0; y < h; y++)
            {
                var di = ((destY + y) * canvasWidth + destX) * 4;
                for (var x = 0; x < w; x++, si += 4, di += 4)
                {
                    int a = src[si + 3];
                    if (a == 0) continue;
                    if (a == 255 && fade == 256)
                    {
                        canvas[di] = src[si];
                        canvas[di + 1] = src[si + 1];
                        canvas[di + 2] = src[si + 2];
                        canvas[di + 3] = 255;
                        continue;
                    }

                    var keep = 255 - ((a * fade) >> 8);
                    for (var c = 0; c < 3; c++)
                    {
                        canvas[di + c] = (byte)Math.Min(255, ((src[si + c] * fade) >> 8) + (canvas[di + c] * keep + 127) / 255);
                    }

                    canvas[di + 3] = 255;
                }
            }
        }
    }

    private static void BlitText(
        byte[] canvas,
        int canvasWidth,
        int destX,
        int destY,
        int destW,
        int destH,
        PreviewLayer layer,
        float opacity)
    {
        // Soft panel behind glyphs so text stays readable on any base frame.
        BlitSolid(canvas, canvasWidth, destX, destY, destW, destH, 18, 18, 18, Math.Min(1f, opacity * 0.72f));

        using var bitmap = new Bitmap(destW, destH, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.Clear(Color.Transparent);
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            using var brush = new SolidBrush(Color.FromArgb(235, 242, 246));
            using var font = new Font("Segoe UI", Math.Max(8f, destH * 0.45f), FontStyle.Bold, GraphicsUnit.Pixel);
            var text = string.IsNullOrWhiteSpace(layer.TextContent) ? "Text" : layer.TextContent;
            g.DrawString(text, font, brush, new RectangleF(4, 2, destW - 8, destH - 4));
        }

        var data = bitmap.LockBits(
            new Rectangle(0, 0, destW, destH),
            ImageLockMode.ReadOnly,
            PixelFormat.Format32bppArgb);
        try
        {
            var row = new byte[destW * 4];
            for (var y = 0; y < destH; y++)
            {
                Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), row, 0, row.Length);
                for (var x = 0; x < destW; x++)
                {
                    var si = x * 4;
                    var a = row[si + 3];
                    if (a == 0)
                    {
                        continue;
                    }

                    var di = ((destY + y) * canvasWidth + (destX + x)) * 4;
                    var pixelOpacity = opacity * (a / 255f);
                    BlendPixel(canvas, di, row[si], row[si + 1], row[si + 2], pixelOpacity);
                }
            }
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
    }

    private static void BlitSolid(
        byte[] canvas,
        int canvasWidth,
        int destX,
        int destY,
        int destW,
        int destH,
        byte b,
        byte g,
        byte r,
        float opacity)
    {
        for (var y = 0; y < destH; y++)
        {
            for (var x = 0; x < destW; x++)
            {
                var di = ((destY + y) * canvasWidth + (destX + x)) * 4;
                BlendPixel(canvas, di, b, g, r, opacity);
            }
        }
    }

    private static void BlendPixel(byte[] canvas, int di, byte b, byte g, byte r, float opacity)
    {
        opacity = Math.Clamp(opacity, 0f, 1f);
        if (opacity >= 0.999f)
        {
            canvas[di] = b;
            canvas[di + 1] = g;
            canvas[di + 2] = r;
            canvas[di + 3] = 255;
            return;
        }

        canvas[di] = (byte)Math.Clamp(canvas[di] + (int)((b - canvas[di]) * opacity), 0, 255);
        canvas[di + 1] = (byte)Math.Clamp(canvas[di + 1] + (int)((g - canvas[di + 1]) * opacity), 0, 255);
        canvas[di + 2] = (byte)Math.Clamp(canvas[di + 2] + (int)((r - canvas[di + 2]) * opacity), 0, 255);
        canvas[di + 3] = 255;
    }
}
