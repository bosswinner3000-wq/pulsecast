using PulseCast.App.Models;
using PulseCast.App.Services;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Milestone 5.3: prefs round-trip for replay, virtual cam, studio, hotkeys.</summary>
public class ReplayStudioPreferencesTests
{
    [Fact]
    public void StreamConfig_Defaults_KeepReplayVirtualCamStudioOff()
    {
        var config = new StreamConfig();
        Assert.False(config.ReplayBufferEnabled);
        Assert.Equal(ReplayBuffer.DefaultSeconds, config.ReplayBufferSeconds);
        Assert.False(config.VirtualCameraEnabled);
        Assert.False(config.StudioModeEnabled);
        Assert.Equal(StudioTransition.Cut, config.StudioTransition);
        Assert.Equal("F9", config.HotkeyGoLive);
        Assert.Equal("F10", config.HotkeyStop);
        Assert.Equal("F8", config.HotkeyMute);
        Assert.Equal("F7", config.HotkeyLayoutSwitch);
        Assert.Equal("F11", config.HotkeySaveReplay);
        Assert.Equal("F6", config.HotkeyTake);
    }

    [Fact]
    public void StreamConfig_RoundTripsPreferences_WithoutSecrets()
    {
        var config = new StreamConfig
        {
            ServerUrl = "rtmp://localhost/live",
            StreamKey = "secret",
            ReplayBufferEnabled = true,
            ReplayBufferSeconds = 45,
            VirtualCameraEnabled = true,
            StudioModeEnabled = true,
            StudioTransition = StudioTransition.Fade,
            HotkeyGoLive = "Ctrl+L",
            HotkeyStop = "Ctrl+Shift+S",
            HotkeyMute = "Ctrl+M",
            HotkeyLayoutSwitch = "Ctrl+1"
        };

        var prefs = config.ToPreferences();
        Assert.True(prefs.ReplayBufferEnabled);
        Assert.Equal(45, prefs.ReplayBufferSeconds);
        Assert.True(prefs.VirtualCameraEnabled);
        Assert.True(prefs.StudioModeEnabled);
        Assert.Equal("Fade", prefs.StudioTransition);
        Assert.Equal("Ctrl+L", prefs.HotkeyGoLive);
        Assert.Equal("Ctrl+Shift+S", prefs.HotkeyStop);
        Assert.Equal("Ctrl+M", prefs.HotkeyMute);
        Assert.Equal("Ctrl+1", prefs.HotkeyLayoutSwitch);
        Assert.Null(prefs.GetType().GetProperty("StreamKey"));

        var restored = StreamConfig.FromPreferences(prefs);
        Assert.True(restored.ReplayBufferEnabled);
        Assert.Equal(45, restored.ReplayBufferSeconds);
        Assert.True(restored.VirtualCameraEnabled);
        Assert.True(restored.StudioModeEnabled);
        Assert.Equal(StudioTransition.Fade, restored.StudioTransition);
        Assert.Equal("Ctrl+L", restored.HotkeyGoLive);
        Assert.Equal(string.Empty, restored.StreamKey);
    }
}
