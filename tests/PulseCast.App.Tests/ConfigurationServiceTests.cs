using Xunit;
using System.Text.Json;
using PulseCast.App.Models;
using PulseCast.App.Services;

namespace PulseCast.App.Tests;

public class ConfigurationServiceTests : IDisposable
{
    private readonly string _tempDir;

    public ConfigurationServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "pulsecast-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }

            var configPath = Path.Combine(AppContext.BaseDirectory, "pulsecast.json");
            if (File.Exists(configPath)) File.Delete(configPath);
            var tmp = configPath + ".tmp";
            if (File.Exists(tmp)) File.Delete(tmp);
        }
        catch
        {
            // best effort cleanup
        }
    }

    [Fact]
    public void Save_DoesNotPersistStreamKey_AndLoad_DropsLegacySecrets()
    {
        var configPath = Path.Combine(AppContext.BaseDirectory, "pulsecast.json");
        File.WriteAllText(configPath, """
            {
              "ServerUrl": "rtmp://localhost/live",
              "StreamKey": "should-not-survive",
              "Encoder": "NVENC",
              "BitrateKbps": 4500
            }
            """);

        var loaded = ConfigurationService.Load();
        Assert.Equal("rtmp://localhost/live", loaded.ServerUrl);
        Assert.Equal("NVENC", loaded.Encoder);
        Assert.Equal(4500, loaded.BitrateKbps);

        ConfigurationService.Save(new StreamConfig
        {
            ServerUrl = "rtmp://localhost/live",
            StreamKey = "ephemeral-key",
            Encoder = "x264",
            BitrateKbps = 6000
        });

        var raw = File.ReadAllText(configPath);
        Assert.DoesNotContain("ephemeral-key", raw, StringComparison.Ordinal);
        Assert.DoesNotContain("StreamKey", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("should-not-survive", raw, StringComparison.Ordinal);

        using var doc = JsonDocument.Parse(raw);
        Assert.True(doc.RootElement.TryGetProperty("ServerUrl", out _));
        Assert.True(doc.RootElement.TryGetProperty("Encoder", out _));
        Assert.True(doc.RootElement.TryGetProperty("BitrateKbps", out _));
    }

    [Fact]
    public void Load_ReturnsDefaults_OnMalformedJson()
    {
        var configPath = Path.Combine(AppContext.BaseDirectory, "pulsecast.json");
        File.WriteAllText(configPath, "{ not-json");

        var loaded = ConfigurationService.Load();
        Assert.Equal("rtmp://localhost/live", loaded.ServerUrl);
        Assert.Equal("Auto", loaded.Encoder);
        Assert.Equal(6000, loaded.BitrateKbps);
    }

    [Fact]
    public void Save_StripsQueryFragmentAndUserinfo_FromServerUrl()
    {
        ConfigurationService.Save(new StreamPreferences
        {
            ServerUrl = "rtmp://user:pass@localhost/live?token=super-secret#frag",
            Encoder = "x264",
            BitrateKbps = 6000
        });

        var raw = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "pulsecast.json"));
        Assert.DoesNotContain("super-secret", raw, StringComparison.Ordinal);
        Assert.DoesNotContain("token=", raw, StringComparison.Ordinal);
        Assert.DoesNotContain("#frag", raw, StringComparison.Ordinal);
        Assert.DoesNotContain("user:pass@", raw, StringComparison.Ordinal);
        Assert.Contains("rtmp://localhost/live", raw, StringComparison.OrdinalIgnoreCase);
    }
}
