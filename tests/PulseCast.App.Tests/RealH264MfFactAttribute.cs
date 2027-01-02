using PulseCast.App.Services;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Runs only where an installed FFmpeg can encode with h264_mf.</summary>
public sealed class RealH264MfFactAttribute : FactAttribute
{
    private static readonly Lazy<string?> Available = new(Probe);

    public RealH264MfFactAttribute()
    {
        if (Available.Value is null)
        {
            Skip = "No FFmpeg with a working h264_mf encoder is installed.";
        }
    }

    internal static string FfmpegPath => Available.Value ?? throw new InvalidOperationException("h264_mf is unavailable.");

    private static string? Probe()
        => FfmpegLocator.TryResolve(null, out var ffmpeg) &&
           new FfmpegProbe().TryRuntimeEncodeAsync(ffmpeg, "h264_mf").GetAwaiter().GetResult()
            ? ffmpeg
            : null;
}
