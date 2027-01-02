using System.Security.Cryptography;
using System.Text.Json;
using PulseCast.App.Services;
using Xunit;

namespace PulseCast.App.Tests;

public class ThirdPartyLicensesTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("pulsecast-licenses-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private void WriteBundle(string sourceUrl)
    {
        var bundle = Directory.CreateDirectory(Path.Combine(_dir, FfmpegLocator.BundleDirectoryName)).FullName;
        var files = new Dictionary<string, string>();
        foreach (var name in new[] { "ffmpeg.exe", ThirdPartyLicenses.ToolchainNoticeFileName })
        {
            var path = Path.Combine(bundle, name);
            File.WriteAllText(path, "content of " + name);
            files[name] = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
        }

        File.WriteAllText(Path.Combine(bundle, FfmpegLocator.BundleManifestFileName),
            JsonSerializer.Serialize(new { license = "LGPL", sourceUrl, files }));
    }

    [Fact]
    public void Load_WithoutBundle_ListsEveryComponent()
    {
        var catalog = ThirdPartyLicenses.Load(_dir);
        Assert.Null(catalog.SourceUrl);
        Assert.Equal(11, catalog.Notices.Count);
        var qr = Assert.Single(catalog.Notices, n => n.Name == "QRCoder");
        Assert.Contains("Raffael Herrmann", qr.Text);
        Assert.Contains("Velopack Ltd.", Assert.Single(catalog.Notices, n => n.Name == "Velopack").Text);
        Assert.Contains(".NET Foundation", Assert.Single(catalog.Notices, n => n.Name == ".NET runtime").Text);
        Assert.Contains(".NET Foundation", Assert.Single(catalog.Notices, n => n.Name == ".NET desktop runtime").Text);
        Assert.All(catalog.Notices, n => Assert.False(string.IsNullOrWhiteSpace(n.Text)));
        Assert.Contains("Independent JPEG Group", catalog.Notices[0].Text);
    }

    [Theory]
    [InlineData("https://example.com/sources.tar", "https://example.com/sources.tar")]
    [InlineData("http://example.com/sources.tar", null)]
    [InlineData("file:///c:/sources.tar", null)]
    public void Load_WithBundle_ShowsHttpsSourceAndRuntimeNotice(string url, string? expected)
    {
        WriteBundle(url);
        var catalog = ThirdPartyLicenses.Load(_dir);
        Assert.Equal(expected, catalog.SourceUrl);
        Assert.Equal(12, catalog.Notices.Count);
        if (expected is not null)
        {
            Assert.Contains(expected, catalog.Summary);
        }
    }

    [Fact]
    public void BuildScript_UsesEveryPinnedInputAndNoGpl()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "global.json")))
        {
            root = root.Parent;
        }

        Assert.NotNull(root);
        var script = File.ReadAllText(Path.Combine(root!.FullName, "scripts", "ffmpeg", "build-ffmpeg.sh"));
        Assert.DoesNotContain("--enable-gpl", script);
        Assert.DoesNotContain("--enable-nonfree", script);

        using var manifest = JsonDocument.Parse(File.ReadAllText(
            Path.Combine(root.FullName, "src", "PulseCast.Core", "Licenses", "ffmpeg-components.json")));
        foreach (var component in manifest.RootElement.GetProperty("components").EnumerateArray())
        {
            Assert.Contains("$work/src/" + component.GetProperty("id").GetString(), script);
            Assert.Matches("^[0-9a-f]{64}$", component.GetProperty("sha256").GetString());
        }

        // The FFmpeg download and the in-app source link must stay on the public releases repository.
        using var pin = JsonDocument.Parse(File.ReadAllText(Path.Combine(root.FullName, "scripts", "ffmpeg-release.json")));
        foreach (var key in new[] { "binaryUrl", "sourceUrl" })
        {
            Assert.StartsWith(VelopackUpdateSource.FeedUrl + "/releases/download/", pin.RootElement.GetProperty(key).GetString());
        }

        // Test workflows must not hand out FFmpeg binaries.
        var build = File.ReadAllText(Path.Combine(root.FullName, ".github", "workflows", "ffmpeg-build.yml"));
        Assert.DoesNotContain("upload-artifact", build);
        var installer = File.ReadAllText(Path.Combine(root.FullName, ".github", "workflows", "windows-installer.yml"));
        Assert.Contains("path: artifacts/installer/releases/SHA256SUMS.txt", installer);
    }
}
