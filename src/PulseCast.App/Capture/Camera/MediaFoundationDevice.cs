using System.Runtime.InteropServices;
using System.Text;

namespace PulseCast.App.Capture.Camera;

internal static class MediaFoundationDevice
{
    public static IMFMediaSource OpenMediaSource(string symbolicLink)
    {
        if (string.IsNullOrWhiteSpace(symbolicLink))
        {
            throw new ArgumentException("A Media Foundation camera symbolic link is required.", nameof(symbolicLink));
        }

        MediaFoundationRuntime.AddRef();
        try
        {
            MediaFoundationInterop.Check(MediaFoundationInterop.MFCreateAttributes(out var attributes, 2));
            try
            {
                MediaFoundationInterop.Check(attributes.SetGUID(
                    MediaFoundationInterop.SourceType,
                    MediaFoundationInterop.SourceTypeVideoCapture));
                MediaFoundationInterop.Check(attributes.SetString(
                    MediaFoundationInterop.VideoCaptureSymbolicLink,
                    symbolicLink));
                MediaFoundationInterop.Check(MediaFoundationInterop.MFCreateDeviceSource(attributes, out var source));
                return source;
            }
            finally
            {
                MediaFoundationInterop.Release(ref attributes);
            }
        }
        catch
        {
            MediaFoundationRuntime.Release();
            throw;
        }
    }

    public static IMFSourceReader CreateReader(IMFMediaSource source, IMFSourceReaderCallback? callback)
    {
        MediaFoundationInterop.Check(MediaFoundationInterop.MFCreateAttributes(out var attributes, 2));
        try
        {
            MediaFoundationInterop.Check(attributes.SetUINT32(MediaFoundationInterop.EnableVideoProcessing, 1));
            if (callback is not null)
            {
                MediaFoundationInterop.Check(attributes.SetUnknown(MediaFoundationInterop.AsyncCallback, callback));
            }

            MediaFoundationInterop.Check(MediaFoundationInterop.MFCreateSourceReaderFromMediaSource(
                source,
                attributes,
                out var reader));
            return reader;
        }
        finally
        {
            MediaFoundationInterop.Release(ref attributes);
        }
    }

    public static IReadOnlyList<CameraCaptureMode> ReadModes(IMFSourceReader reader)
    {
        var modes = new List<CameraCaptureMode>();
        for (uint index = 0; index < 1024; index++)
        {
            var hr = reader.GetNativeMediaType(MediaFoundationInterop.FirstVideoStream, index, out var type);
            if (hr < 0)
            {
                if (hr == MediaFoundationInterop.NoMoreTypes)
                {
                    break;
                }

                MediaFoundationInterop.Check(hr);
            }

            try
            {
                if (TryReadMode(type, out var mode)
                    && !modes.Contains(mode))
                {
                    modes.Add(mode);
                }
            }
            finally
            {
                MediaFoundationInterop.Release(ref type);
            }
        }

        return modes
            .OrderByDescending(mode => mode.Width * mode.Height)
            .ThenByDescending(mode => mode.FramesPerSecond)
            .ThenBy(mode => mode.Subtype, StringComparer.Ordinal)
            .ToArray();
    }

    public static void Shutdown(ref IMFMediaSource? source)
    {
        if (source is null)
        {
            return;
        }

        try { source.Shutdown(); } catch { /* Device teardown is best-effort after disconnect. */ }
        MediaFoundationInterop.Release(ref source);
        MediaFoundationRuntime.Release();
    }

    internal static bool TryMatchMode(IMFMediaType type, CameraCaptureMode mode) =>
        TryReadMode(type, out var native)
        && string.Equals(native.IdentityKey, mode.IdentityKey, StringComparison.Ordinal);

    private static bool TryReadMode(IMFMediaType type, out CameraCaptureMode mode)
    {
        mode = null!;
        if (type.GetUINT64(MediaFoundationInterop.FrameSize, out var packedSize) < 0
            || type.GetUINT64(MediaFoundationInterop.FrameRate, out var packedRate) < 0
            || type.GetGUID(MediaFoundationInterop.Subtype, out var subtype) < 0)
        {
            return false;
        }

        var (width, height) = MediaFoundationInterop.UnpackRatio(packedSize);
        var (rateNumerator, rateDenominator) = MediaFoundationInterop.UnpackRatio(packedRate);
        if (width == 0 || height == 0 || width > int.MaxValue || height > int.MaxValue
            || rateNumerator == 0 || rateDenominator == 0)
        {
            return false;
        }

        var framesPerSecond = (int)Math.Round(rateNumerator / (double)rateDenominator);
        if (framesPerSecond <= 0)
        {
            return false;
        }

        mode = CreateMode(width, height, rateNumerator, rateDenominator, subtype);
        return true;
    }

    internal static CameraCaptureMode CreateMode(
        uint width,
        uint height,
        uint rateNumerator,
        uint rateDenominator,
        Guid subtype)
    {
        var framesPerSecond = (int)Math.Round(rateNumerator / (double)rateDenominator);
        return new CameraCaptureMode(
            (int)width,
            (int)height,
            framesPerSecond,
            SubtypeName(subtype),
            rateNumerator,
            rateDenominator);
    }

    private static string SubtypeName(Guid subtype)
    {
        var bytes = subtype.ToByteArray()[..4];
        if (bytes.All(value => value is >= 32 and <= 126))
        {
            return Encoding.ASCII.GetString(bytes).TrimEnd('\0');
        }

        return subtype.ToString("N")[..8].ToUpperInvariant();
    }
}
