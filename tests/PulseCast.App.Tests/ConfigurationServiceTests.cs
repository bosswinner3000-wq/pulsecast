using Xunit;
using System.Text.Json;
using PulseCast.App.Models;
using PulseCast.App.Services;

namespace PulseCast.App.Tests;

[Collection("PulseCastConfigFile")]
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

    [Fact]
    public void Load_LegacyFileWithoutPlatform_InfersFromServerUrl()
    {
        var configPath = Path.Combine(AppContext.BaseDirectory, "pulsecast.json");
        File.WriteAllText(configPath, """
            {
              "ServerUrl": "rtmp://live.twitch.tv/app",
              "Encoder": "x264",
              "BitrateKbps": 4500
            }
            """);

        var loaded = ConfigurationService.Load();
        Assert.Equal(StreamingPlatform.Twitch, loaded.Platform);
        Assert.Equal("rtmp://live.twitch.tv/app", loaded.ServerUrl);
    }

    [Fact]
    public void Load_ExplicitPlatform_IsNotReplacedByServerUrlInference()
    {
        var configPath = Path.Combine(AppContext.BaseDirectory, "pulsecast.json");
        File.WriteAllText(configPath, """
            {
              "ServerUrl": "rtmp://live.twitch.tv/app",
              "Encoder": "Auto",
              "BitrateKbps": 6000,
              "Platform": "Custom"
            }
            """);

        var loaded = ConfigurationService.Load();
        Assert.Equal(StreamingPlatform.Custom, loaded.Platform);
    }

    [Fact]
    public void Save_PreservesLocalRecordingPath_WhenRecordLocallyIsFalse()
    {
        ConfigurationService.Save(new StreamPreferences
        {
            ServerUrl = "rtmp://localhost/live",
            Encoder = "Auto",
            BitrateKbps = 6000,
            Platform = StreamingPlatform.LocalTest,
            RecordLocally = false,
            LocalRecordingPath = @"D:\clips\custom.mp4"
        });

        var loaded = ConfigurationService.Load();
        Assert.False(loaded.RecordLocally);
        Assert.Equal(@"D:\clips\custom.mp4", loaded.LocalRecordingPath);
    }

    [Fact]
    public void ApplyVideoQualityStepDown_PersistsReducedBitrate_WithoutAnotherGoLive()
    {
        ConfigurationService.Save(new StreamPreferences
        {
            ServerUrl = "rtmp://localhost/live",
            Encoder = "Auto",
            BitrateKbps = 6000,
            Platform = StreamingPlatform.Custom
        });

        var service = new StreamService();
        var result = service.ApplyVideoQualityStepDown(6000);
        Assert.Equal(4500, result.NewBitrateKbps);

        var loaded = ConfigurationService.Load();
        Assert.Equal(4500, loaded.BitrateKbps);
        Assert.Equal("rtmp://localhost/live", loaded.ServerUrl);
        var raw = File.ReadAllText(ConfigurationService.ConfigFilePath);
        Assert.DoesNotContain("StreamKey", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("unit-test-key", raw, StringComparison.Ordinal);
    }

    [Fact]
    public void ApplyVideoQualityStepDown_DoesNotOverwriteCorruptPreferences()
    {
        var path = ConfigurationService.ConfigFilePath;
        var corrupt = """
            {
              "ServerUrl": "rtmps://keep-me.example/live2",
              "Encoder": "NVENC",
              "BitrateKbps": 4500,
            """;
        File.WriteAllText(path, corrupt);
        var before = File.ReadAllText(path);
        Assert.False(ConfigurationService.TryLoad(out _));

        var service = new StreamService();
        var result = service.ApplyVideoQualityStepDown(6000);
        Assert.Equal(4500, result.NewBitrateKbps);

        Assert.Equal(before, File.ReadAllText(path));
        Assert.Contains("keep-me.example", File.ReadAllText(path), StringComparison.Ordinal);
    }

    [Fact]
    public void ApplyVideoQualityStepDown_AtFloor_DoesNotRewriteSavedBitrate()
    {
        ConfigurationService.Save(new StreamPreferences
        {
            ServerUrl = "rtmp://localhost/live",
            Encoder = "Auto",
            BitrateKbps = 6000,
            Platform = StreamingPlatform.Custom
        });

        var before = File.ReadAllText(ConfigurationService.ConfigFilePath);
        var service = new StreamService();
        var result = service.ApplyVideoQualityStepDown(500);
        Assert.Equal(500, result.NewBitrateKbps);
        Assert.DoesNotContain("from 500 kbps to 500 kbps", result.Explanation, StringComparison.Ordinal);
        Assert.Equal(before, File.ReadAllText(ConfigurationService.ConfigFilePath));
    }

    [Fact]
    public void PathToPersist_KeepsCustomPath_AndDropsBlank()
    {
        Assert.Equal(@"D:\clips\custom.mp4", LocalRecordingPaths.PathToPersist(@"  D:\clips\custom.mp4  "));
        Assert.Null(LocalRecordingPaths.PathToPersist("   "));
        Assert.Null(LocalRecordingPaths.PathToPersist(null));
    }
}
