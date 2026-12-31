using System.Runtime.InteropServices;

namespace PulseCast.App.Capture.Camera;

internal static class MediaFoundationFrameConverter
{
    public static byte[] CopyBgra32(IntPtr source, int sourceLength, int stride, int width, int height)
    {
        if (source == IntPtr.Zero)
        {
            throw new ArgumentNullException(nameof(source));
        }

        if (width <= 0 || height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width));
        }

        var rowBytes = checked(width * 4);
        var absoluteStride = Math.Abs((long)stride);
        if (absoluteStride < rowBytes)
        {
            throw new ArgumentException("The camera frame stride is smaller than one BGRA row.", nameof(stride));
        }

        var required = checked((height - 1) * absoluteStride + rowBytes);
        if (sourceLength < required)
        {
            throw new ArgumentException("The camera buffer is shorter than its reported frame dimensions.", nameof(sourceLength));
        }

        var output = new byte[checked(rowBytes * height)];
        var row = new byte[rowBytes];
        for (var y = 0; y < height; y++)
        {
            var sourceRow = stride >= 0 ? y * absoluteStride : (height - 1 - y) * absoluteStride;
            Marshal.Copy(source + (nint)sourceRow, row, 0, rowBytes);
            for (var x = 3; x < row.Length; x += 4)
            {
                row[x] = 255;
            }

            Buffer.BlockCopy(row, 0, output, y * rowBytes, rowBytes);
        }

        return output;
    }
}
