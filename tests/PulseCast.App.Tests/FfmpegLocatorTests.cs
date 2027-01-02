using Xunit;
using PulseCast.App.Services;

namespace PulseCast.App.Tests;

public class FfmpegLocatorTests
{
    [Fact]
    public void TryResolve_PrefersConfiguredExistingPath()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pulsecast-ffmpeg-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var configured = Path.Combine(dir, "custom-ffmpeg.exe");
            File.WriteAllText(configured, "stub");
            var local = Path.Combine(dir, "ffmpeg.exe");
            File.WriteAllText(local, "stub");

            Assert.True(FfmpegLocator.TryResolve(configured, out var resolved, appBaseDirectory: dir));
            Assert.Equal(Path.GetFullPath(configured), resolved);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void TryResolve_UsesAppLocalBeforeMissingConfiguredName()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pulsecast-ffmpeg-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var local = Path.Combine(dir, "ffmpeg.exe");
            File.WriteAllText(local, "stub");

            Assert.True(FfmpegLocator.TryResolve("ffmpeg", out var resolved, appBaseDirectory: dir));
            Assert.Equal(Path.GetFullPath(local), resolved);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void TryResolve_ReturnsFalse_WhenNothingFound()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pulsecast-ffmpeg-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            Assert.False(FfmpegLocator.TryResolve(
                "definitely-missing-ffmpeg-" + Guid.NewGuid().ToString("N"),
                out _,
                appBaseDirectory: dir));
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void TryResolve_FailsClosed_WhenExplicitPathMissing()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pulsecast-ffmpeg-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            // App-local ffmpeg exists, but a mistyped absolute path must not fall back to it.
            File.WriteAllText(Path.Combine(dir, "ffmpeg.exe"), "stub");
            var missing = Path.Combine(dir, "missing", "ffmpeg.exe");

            Assert.False(FfmpegLocator.TryResolve(missing, out _, appBaseDirectory: dir));
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { /* ignore */ }
        }
    }
}
