using System.Runtime.InteropServices;

namespace PulseCast.App.Capture.Camera;

internal static class MediaFoundationFrameConverter
{
    public static byte[] CopyBgra32(
        IntPtr source,
        int sourceLength,
        int stride,
        int width,
        int height,
        CameraFrameBufferPool? pool = null)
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

        var length = checked(rowBytes * height);
        var output = pool is null ? new byte[length] : pool.Rent(length);
        if (stride == rowBytes)
        {
            Marshal.Copy(source, output, 0, output.Length);
        }
        else
        {
            for (var y = 0; y < height; y++)
            {
                var sourceRow = stride >= 0 ? y * absoluteStride : (height - 1 - y) * absoluteStride;
                Marshal.Copy(source + (nint)sourceRow, output, y * rowBytes, rowBytes);
            }
        }

        for (var x = 3; x < length; x += 4)
        {
            output[x] = 255;
        }

        return output;
    }
}

/// <summary>Reuses exact-size frame buffers for one camera source.</summary>
internal sealed class CameraFrameBufferPool
{
    private const int MaxRetained = 4;
    private readonly object _gate = new();
    private readonly Stack<byte[]> _free = new();

    public byte[] Rent(int length)
    {
        lock (_gate)
        {
            while (_free.Count > 0)
            {
                var buffer = _free.Pop();
                if (buffer.Length == length)
                {
                    return buffer;
                }
            }
        }

        return new byte[length];
    }

    public void Return(byte[] buffer)
    {
        lock (_gate)
        {
            if (_free.Count < MaxRetained)
            {
                _free.Push(buffer);
            }
        }
    }
}
