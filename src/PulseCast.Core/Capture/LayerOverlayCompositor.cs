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
        => Apply(canvas, canvasWidth, canvasHeight, graph, standIn: null);

    /// <summary>Leaves out the empty camera slot and draws <paramref name="standIn"/> beneath overlays.</summary>
    private static IEnumerable<PreviewLayerGraph.VisibleLayerPaint> WithStandIn(
        PreviewLayerGraph.VisibleLayerPaint[] layers, PreviewLayer standIn) =>
        layers.Where(p => p.Layer.Kind != PreviewLayerKind.CameraStub)
            .OrderBy(p => ReferenceEquals(p.Layer, standIn) ? 0 : 1);

    internal static void Apply(byte[] canvas, int canvasWidth, int canvasHeight, PreviewLayerGraph graph, PreviewLayer? standIn)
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

        var snapshot = graph.SnapshotVisiblePaint();
        var layers = standIn is null ? snapshot : WithStandIn(snapshot, standIn);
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

        var snapshot = graph.SnapshotVisiblePaint();
        IEnumerable<PreviewLayerGraph.VisibleLayerPaint> layers = snapshot;
        if (vertical.IsCameraOnly)
        {
            layers = vertical.StandIn() is { } standIn
                ? WithStandIn(snapshot, standIn)
                : snapshot.OrderBy(p => VerticalCanvas.IsBackdrop(p.Layer, null) ? 0 : 1);
        }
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
                paint.Layer.VerticalScale,
                fill: placement.FillsBox);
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
        LayerScaleCache cache,
        bool fill = false)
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
                    cache,
                    fill);
                break;
            case PreviewLayerKind.Text:
                BlitText(canvas, canvasWidth, destX, destY, destW, destH, layer, opacity, cache);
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
        LayerScaleCache cache,
        bool fill)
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
                if (fill) VerticalCanvas.FillCrop(frame.Width, frame.Height, destW, destH, ref cropLeft, ref cropTop, ref cropRight, ref cropBottom);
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
        float opacity,
        LayerScaleCache cache)
    {
        // Soft panel behind glyphs so text stays readable on any base frame.
        BlitSolid(canvas, canvasWidth, destX, destY, destW, destH, 18, 18, 18, Math.Min(1f, opacity * 0.72f));

        var text = string.IsNullOrWhiteSpace(layer.TextContent) ? "Text" : layer.TextContent;
        var glyphs = cache.GetText(text, destW, destH, RenderText);
        for (var y = 0; y < destH; y++)
        {
            var si = y * destW * 4;
            var di = ((destY + y) * canvasWidth + destX) * 4;
            for (var x = 0; x < destW; x++, si += 4, di += 4)
            {
                var a = glyphs[si + 3];
                if (a == 0)
                {
                    continue;
                }

                var pixelOpacity = opacity * (a / 255f);
                BlendPixel(canvas, di, glyphs[si], glyphs[si + 1], glyphs[si + 2], pixelOpacity);
            }
        }
    }

    private static byte[] RenderText(string text, int destW, int destH)
    {
        using var bitmap = new Bitmap(destW, destH, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.Clear(Color.Transparent);
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            using var brush = new SolidBrush(Color.FromArgb(235, 242, 246));
            using var font = new Font("Segoe UI", Math.Max(8f, destH * 0.45f), FontStyle.Bold, GraphicsUnit.Pixel);
            g.DrawString(text, font, brush, new RectangleF(4, 2, destW - 8, destH - 4));
        }

        var glyphs = new byte[checked(destW * destH * 4)];
        var data = bitmap.LockBits(
            new Rectangle(0, 0, destW, destH),
            ImageLockMode.ReadOnly,
            PixelFormat.Format32bppArgb);
        try
        {
            for (var y = 0; y < destH; y++)
            {
                Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), glyphs, y * destW * 4, destW * 4);
            }
        }
        finally
        {
            bitmap.UnlockBits(data);
        }

        return glyphs;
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
        opacity = Math.Clamp(opacity, 0f, 1f);
        var start = (destY * canvasWidth + destX) * 4;
        var stride = canvasWidth * 4;
        if (opacity >= 0.999f)
        {
            var pixels = MemoryMarshal.Cast<byte, uint>(canvas.AsSpan());
            var color = b | ((uint)g << 8) | ((uint)r << 16) | 0xFF000000u;
            for (var y = 0; y < destH; y++)
            {
                pixels.Slice((destY + y) * canvasWidth + destX, destW).Fill(color);
            }

            return;
        }

        // One table per channel gives the same result as BlendPixel.
        Span<byte> table = stackalloc byte[768];
        for (var i = 0; i < 256; i++)
        {
            table[i] = (byte)Math.Clamp(i + (int)((b - i) * opacity), 0, 255);
            table[256 + i] = (byte)Math.Clamp(i + (int)((g - i) * opacity), 0, 255);
            table[512 + i] = (byte)Math.Clamp(i + (int)((r - i) * opacity), 0, 255);
        }

        for (var y = 0; y < destH; y++, start += stride)
        {
            var row = canvas.AsSpan(start, destW * 4);
            for (var i = 0; i + 3 < row.Length; i += 4)
            {
                row[i] = table[row[i]];
                row[i + 1] = table[256 + row[i + 1]];
                row[i + 2] = table[512 + row[i + 2]];
                row[i + 3] = 255;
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
