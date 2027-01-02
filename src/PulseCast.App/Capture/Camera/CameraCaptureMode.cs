namespace PulseCast.App.Capture.Camera;

/// <summary>
/// One mode the connected device actually reports. Basic UI shows
/// <see cref="DisplayLabel"/> (e.g. 4K · 30 fps); format jargon stays secondary.
/// </summary>
public sealed record CameraCaptureMode(
    int Width,
    int Height,
    int FramesPerSecond,
    string Subtype,
    uint FrameRateNumerator = 0,
    uint FrameRateDenominator = 0)
{
    internal (uint Numerator, uint Denominator) CaptureFrameRate =>
        FrameRateNumerator > 0 && FrameRateDenominator > 0
            ? (FrameRateNumerator, FrameRateDenominator)
            : ((uint)FramesPerSecond, 1);

    /// <summary>
    /// Exact capture identity: size, native frame-rate ratio, and subtype.
    /// Display labels can collide (for example 30000/1001 and 30/1 both show 30 fps).
    /// </summary>
    public string IdentityKey
    {
        get
        {
            var (numerator, denominator) = CaptureFrameRate;
            return $"{Width}x{Height}:{numerator}/{denominator}:{Subtype}";
        }
    }

    public string DisplayLabel
    {
        get
        {
            var size = (Width, Height) switch
            {
                (3840, 2160) => "4K",
                (2560, 1440) => "1440p",
                (1920, 1080) => "1080p",
                (1280, 720) => "720p",
                (640, 480) => "480p",
                _ => $"{Width}×{Height}"
            };
            return $"{size} · {FramesPerSecond} fps";
        }
    }

    /// <summary>MJPEG is shown as JPEG in Basic; other subtypes keep their short name.</summary>
    public string BasicFormatLabel
    {
        get
        {
            var raw = (Subtype ?? string.Empty).Trim();
            if (raw.Equals("MJPG", StringComparison.OrdinalIgnoreCase)
                || raw.Equals("MJPEG", StringComparison.OrdinalIgnoreCase))
            {
                return "JPEG";
            }

            return string.IsNullOrEmpty(raw) ? "—" : raw.ToUpperInvariant();
        }
    }

    /// <summary>Prefer 1080p30 when reported; otherwise the first mode (never invent).</summary>
    public static CameraCaptureMode AutoPick(IReadOnlyList<CameraCaptureMode> modes)
    {
        if (modes is null || modes.Count == 0)
        {
            throw new ArgumentException("Device reported no modes.", nameof(modes));
        }

        var preferred = modes.FirstOrDefault(m => m.Width == 1920 && m.Height == 1080 && m.FramesPerSecond == 30);
        return preferred ?? modes[0];
    }
}
