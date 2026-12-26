using System.Text.Json;
using PulseCast.App.Capture;
using PulseCast.App.Models;
using PulseCast.App.Services;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>
/// Milestone 3.1 layouts and sources are session state. Non-secret stream
/// preferences still persist; stream keys and layout graphs do not.
/// </summary>
[Collection("PulseCastConfigFile")]
public class LayoutPersistenceTests : IDisposable
{
    public LayoutPersistenceTests()
    {
        CleanupConfig();
    }

    public void Dispose() => CleanupConfig();

    [Fact]
    public void SavePreferences_DoesNotWriteLayoutOrSourceGraphOrStreamKey()
    {
        var service = new StreamService();
        service.Layouts.Apply(NamedLayoutKind.Camera);
        service.Layers.AddFromSource(SourceKind.YourPhone);

        ConfigurationService.Save(new StreamConfig
        {
            ServerUrl = "rtmp://localhost/live",
            StreamKey = "must-not-persist",
            Encoder = "x264",
            BitrateKbps = 4500
        });

        var raw = File.ReadAllText(ConfigurationService.ConfigFilePath);
        Assert.DoesNotContain("must-not-persist", raw, StringComparison.Ordinal);
        Assert.DoesNotContain("StreamKey", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("NamedLayout", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ScreenAndCamera", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Your phone", raw, StringComparison.OrdinalIgnoreCase);

        using var doc = JsonDocument.Parse(raw);
        Assert.True(doc.RootElement.TryGetProperty("ServerUrl", out _));
        Assert.False(doc.RootElement.TryGetProperty("Layout", out _));
        Assert.False(doc.RootElement.TryGetProperty("Sources", out _));

        var loaded = ConfigurationService.Load();
        Assert.Equal("rtmp://localhost/live", loaded.ServerUrl);
        Assert.Equal(4500, loaded.BitrateKbps);

        var restarted = new StreamService();
        Assert.Equal(NamedLayoutKind.Screen, restarted.Layouts.Current);
        Assert.Empty(restarted.Layers.Layers);
    }

    private static void CleanupConfig()
    {
        try
        {
            var configPath = ConfigurationService.ConfigFilePath;
            if (File.Exists(configPath))
            {
                File.Delete(configPath);
            }

            var tmp = configPath + ".tmp";
            if (File.Exists(tmp))
            {
                File.Delete(tmp);
            }
        }
        catch
        {
            // Best-effort cleanup.
        }
    }
}
