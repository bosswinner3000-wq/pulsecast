using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace PulseCast.App.Capture;

/// <summary>A picture file chosen for an image layer. <see cref="Picture"/> is null when it could not be loaded.</summary>
internal sealed record LayerImage(string Path, LayerPicture? Picture, string? Issue, bool IsLoading = false)
{
    internal static LayerImage Pending(string path) => new(path, null, null, IsLoading: true);

    internal const string MissingIssue = "PulseCast can't find this image. It may have been moved or deleted. Choose the image again.";
    internal const string UnreadableIssue = "PulseCast can't open this file as an image. Choose a PNG, JPEG, BMP, GIF, or TIFF file.";
    internal const string TooLargeIssue = "This image is too large. Choose a smaller image.";
    internal const string LimitIssue = "Too many images are in use. Remove one, then choose this image again.";
    internal const string NotSavedIssue = "This image's file location couldn't be saved. Choose the image again.";

    internal const string PickerFilter = "Images (*.png, *.jpg, *.jpeg, *.bmp, *.gif, *.tif, *.tiff)|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff";
    internal const int MaxPathLength = 1000;
    internal const long MaxFileBytes = 64L * 1024 * 1024;
    internal const long MaxSourcePixels = 100_000_000;
    /// <summary>Larger pictures are shrunk once at load to bound memory.</summary>
    internal const long MaxStoredPixels = 2560L * 1440;
    internal const long MaxTotalPixels = 8 * MaxStoredPixels;

    private static readonly Guid[] Formats =
        [ImageFormat.Png.Guid, ImageFormat.Jpeg.Guid, ImageFormat.Bmp.Guid, ImageFormat.Gif.Guid, ImageFormat.Tiff.Guid];

    /// <summary>Only full file paths are accepted, never web addresses or Windows device paths.</summary>
    internal static bool IsUsablePath(string? path) =>
        !string.IsNullOrWhiteSpace(path) && path.Length <= MaxPathLength
        && path.IndexOfAny(System.IO.Path.GetInvalidPathChars()) < 0
        && !path.Contains("://", StringComparison.Ordinal)
        && !path.Replace('/', '\\').StartsWith(@"\\.\", StringComparison.Ordinal)
        && !path.Replace('/', '\\').StartsWith(@"\\?\", StringComparison.Ordinal)
        && !path.Replace('/', '\\').StartsWith(@"\??\", StringComparison.Ordinal)
        && System.IO.Path.IsPathFullyQualified(path);

    internal static string NameFor(string path)
    {
        var name = IsUsablePath(path) ? System.IO.Path.GetFileName(path) : string.Empty;
        return string.IsNullOrWhiteSpace(name) ? "Image" : name;
    }

    /// <summary>Reads and decodes a picture. Never throws for a bad file and never keeps the file open.</summary>
    internal static LayerImage Load(string path, long budget = MaxTotalPixels)
    {
        if (!IsUsablePath(path)) return new(path, null, UnreadableIssue);
        try
        {
            byte[] bytes;
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                if (file.Length > MaxFileBytes) return new(path, null, TooLargeIssue);
                if (file.Length == 0) return new(path, null, UnreadableIssue);
                bytes = new byte[file.Length];
                file.ReadExactly(bytes);
            }

            using var stream = new MemoryStream(bytes, writable: false);
            using var image = Image.FromStream(stream, useEmbeddedColorManagement: false, validateImageData: false);
            if (!Formats.Contains(image.RawFormat.Guid) || image.Width <= 0 || image.Height <= 0)
                return new(path, null, UnreadableIssue);

            var pixels = (long)image.Width * image.Height;
            if (pixels > MaxSourcePixels) return new(path, null, TooLargeIssue);
            var scale = pixels > MaxStoredPixels ? Math.Sqrt((double)MaxStoredPixels / pixels) : 1d;
            var width = Math.Max(1, (int)(image.Width * scale));
            var height = Math.Max(1, (int)(image.Height * scale));
            if ((long)width * height > budget) return new(path, null, LimitIssue);

            using var copy = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
            var rect = new Rectangle(0, 0, width, height);
            using (var g = Graphics.FromImage(copy))
            using (var edges = new ImageAttributes())
            {
                g.CompositingMode = CompositingMode.SourceCopy;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.InterpolationMode = scale < 1 ? InterpolationMode.HighQualityBicubic : InterpolationMode.NearestNeighbor;
                edges.SetWrapMode(WrapMode.TileFlipXY);
                g.DrawImage(image, rect, 0, 0, image.Width, image.Height, GraphicsUnit.Pixel, edges);
            }

            if (Orientation(image) is { } turn) copy.RotateFlip(turn);

            var bgra = new byte[copy.Width * copy.Height * 4];
            var data = copy.LockBits(new Rectangle(0, 0, copy.Width, copy.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
            try
            {
                var row = copy.Width * 4;
                for (var y = 0; y < copy.Height; y++) Marshal.Copy(data.Scan0 + y * data.Stride, bgra, y * row, row);
            }
            finally
            {
                copy.UnlockBits(data);
            }

            return new(path, new LayerPicture(bgra, copy.Width, copy.Height), null);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return new(path, null, MissingIssue);
        }
        catch (Exception)
        {
            // GDI+ reports damaged files with many exception types, including OutOfMemoryException.
            return new(path, null, UnreadableIssue);
        }
    }

    /// <summary>Phones store photos sideways with an EXIF orientation tag.</summary>
    private static RotateFlipType? Orientation(Image image)
    {
        const int tag = 0x0112;
        if (!image.PropertyIdList.Contains(tag) || image.GetPropertyItem(tag)?.Value is not { Length: >= 2 } v) return null;
        return BitConverter.ToUInt16(v, 0) switch
        {
            2 => RotateFlipType.RotateNoneFlipX,
            3 => RotateFlipType.Rotate180FlipNone,
            4 => RotateFlipType.Rotate180FlipX,
            5 => RotateFlipType.Rotate90FlipX,
            6 => RotateFlipType.Rotate90FlipNone,
            7 => RotateFlipType.Rotate270FlipX,
            8 => RotateFlipType.Rotate270FlipNone,
            _ => null
        };
    }
}

/// <summary>Decoded, immutable pixels in premultiplied BGRA.</summary>
internal sealed class LayerPicture(byte[] bgra, int width, int height)
{
    public byte[] Bgra { get; } = bgra;
    public int Width { get; } = width;
    public int Height { get; } = height;
    public long Pixels => (long)Width * Height;
}

/// <summary>One output lane's scaled copy of a picture, fitted inside its box without stretching.</summary>
internal sealed class LayerPictureCache
{
    private readonly record struct Key(LayerPicture Picture, int Left, int Top, int CropWidth, int CropHeight, int Width, int Height);

    private Key _key;
    private byte[]? _scaled;

    public object Gate { get; } = new();
    public int Width => _key.Width;
    public int Height => _key.Height;

    public void Drop()
    {
        lock (Gate)
        {
            _scaled = null;
            _key = default;
        }
    }

    /// <summary>Returns pixels valid only while the caller holds <see cref="Gate"/>.</summary>
    public byte[] GetScaled(LayerPicture p, int boxWidth, int boxHeight, float cropLeft, float cropTop, float cropRight, float cropBottom)
    {
        var left = Math.Min(p.Width - 1, (int)(cropLeft * p.Width));
        var top = Math.Min(p.Height - 1, (int)(cropTop * p.Height));
        var cw = Math.Max(1, p.Width - left - (int)(cropRight * p.Width));
        var ch = Math.Max(1, p.Height - top - (int)(cropBottom * p.Height));
        var scale = Math.Min((double)boxWidth / cw, (double)boxHeight / ch);
        var w = Math.Clamp((int)Math.Round(cw * scale), 1, boxWidth);
        var h = Math.Clamp((int)Math.Round(ch * scale), 1, boxHeight);
        var key = new Key(p, left, top, cw, ch, w, h);
        if (_scaled is not null && key == _key) return _scaled;

        _scaled = Resample(p, key);
        _key = key;
        return _scaled;
    }

    private static byte[] Resample(LayerPicture p, Key k)
    {
        var (xs, xw) = Taps(k.CropWidth, k.Width);
        var (ys, yw) = Taps(k.CropHeight, k.Height);
        var mid = new float[k.Width * k.CropHeight * 4];
        var src = p.Bgra;
        for (var y = 0; y < k.CropHeight; y++)
        {
            var rowStart = ((k.Top + y) * p.Width + k.Left) * 4;
            var o = y * k.Width * 4;
            for (var x = 0; x < k.Width; x++, o += 4)
            {
                var weights = xw[x];
                var i = rowStart + xs[x] * 4;
                float b = 0, g = 0, r = 0, a = 0;
                for (var t = 0; t < weights.Length; t++, i += 4)
                {
                    var f = weights[t];
                    b += src[i] * f; g += src[i + 1] * f; r += src[i + 2] * f; a += src[i + 3] * f;
                }

                mid[o] = b; mid[o + 1] = g; mid[o + 2] = r; mid[o + 3] = a;
            }
        }

        var stride = k.Width * 4;
        var output = new byte[stride * k.Height];
        var acc = new float[stride];
        for (var y = 0; y < k.Height; y++)
        {
            Array.Clear(acc);
            var weights = yw[y];
            for (var t = 0; t < weights.Length; t++)
            {
                var f = weights[t];
                var i = (ys[y] + t) * stride;
                for (var c = 0; c < stride; c++) acc[c] += mid[i + c] * f;
            }

            for (var c = 0; c < stride; c++) output[y * stride + c] = (byte)Math.Clamp((int)(acc[c] + 0.5f), 0, 255);
        }

        return output;
    }

    /// <summary>Triangle filter, widened when shrinking so every source pixel counts.</summary>
    private static (int[] Starts, float[][] Weights) Taps(int from, int to)
    {
        var starts = new int[to];
        var weights = new float[to][];
        var ratio = (double)from / to;
        var radius = Math.Max(1d, ratio);
        for (var i = 0; i < to; i++)
        {
            var center = (i + 0.5) * ratio - 0.5;
            var first = Math.Max(0, (int)Math.Ceiling(center - radius));
            var last = Math.Min(from - 1, (int)Math.Floor(center + radius));
            var w = new float[last - first + 1];
            double sum = 0;
            for (var t = 0; t < w.Length; t++) sum += w[t] = (float)Math.Max(0, 1 - Math.Abs(first + t - center) / radius);
            for (var t = 0; t < w.Length; t++) w[t] = (float)(w[t] / sum);
            starts[i] = first;
            weights[i] = w;
        }

        return (starts, weights);
    }
}
