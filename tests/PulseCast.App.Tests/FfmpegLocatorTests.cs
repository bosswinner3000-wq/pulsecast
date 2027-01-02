using Xunit;
using PulseCast.App.Services;

namespace PulseCast.App.Tests;

public class FfmpegLocatorTests
{
    [Theory]
    [InlineData("valid", true)]
    [InlineData("tampered", false)]
    [InlineData("gpl", false)]
    [InlineData("no-manifest", false)]
    [InlineData("bad-json", false)]
    [InlineData("extra-dll", false)]
    [InlineData("traversal", false)]
    public void TryResolve_BundleIsVerifiedAndFailsClosed(string variant, bool expected)
    {
        var dir = Path.Combine(Path.GetTempPath(), "pulsecast-ffmpeg-" + Guid.NewGuid().ToString("N"));
        var bundle = Directory.CreateDirectory(Path.Combine(dir, FfmpegLocator.BundleDirectoryName)).FullName;
        try
        {
            // A loose copy must never be used when a bundle is present.
            File.WriteAllText(Path.Combine(dir, "ffmpeg.exe"), "loose");
            var exe = Path.Combine(bundle, "ffmpeg.exe");
            File.WriteAllText(exe, "bundled");
            var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(exe)));
            var manifest = Path.Combine(bundle, FfmpegLocator.BundleManifestFileName);
            var license = variant == "gpl" ? "GPL" : "LGPL";
            var name = variant == "traversal" ? "../ffmpeg.exe" : "ffmpeg.exe";
            File.WriteAllText(manifest, "{\"license\":\"" + license + "\",\"files\":{\"" + name + "\":\"" + hash + "\"}}");
            switch (variant)
            {
                case "tampered": File.WriteAllText(exe, "changed"); break;
                case "no-manifest": File.Delete(manifest); break;
                case "bad-json": File.WriteAllText(manifest, "[]"); break;
                case "extra-dll": File.WriteAllText(Path.Combine(bundle, "extra.dll"), "x"); break;
            }

            Assert.Equal(expected, FfmpegLocator.TryResolve("ffmpeg", out var resolved, appBaseDirectory: dir));
            Assert.Equal(expected ? Path.GetFullPath(exe) : string.Empty, resolved);
            Assert.Contains("Reinstall PulseCast", FfmpegLocator.DescribeMissing(dir));
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { /* ignore */ }
        }
    }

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
