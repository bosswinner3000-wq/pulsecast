using PulseCast.App.Capture;
using PulseCast.App.Services;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Milestone 5.3: Advanced hotkeys for go live, stop, mute, layout switch.</summary>
public class StudioHotkeysTests
{
    [Fact]
    public void Defaults_LiveInAdvanced_WithSensibleBindings()
    {
        var hotkeys = StudioHotkeys.CreateDefaults();
        Assert.Equal("F9", hotkeys.GoLive);
        Assert.Equal("F10", hotkeys.Stop);
        Assert.Equal("F8", hotkeys.Mute);
        Assert.Equal("F7", hotkeys.LayoutSwitch);
        Assert.Equal("F11", hotkeys.SaveReplay);
        Assert.Equal("F6", hotkeys.Take);
        Assert.True(StudioHotkeys.ConfiguredInAdvanced);
    }

    [Fact]
    public void Parse_AcceptsFunctionAndModifierKeys()
    {
        Assert.True(StudioHotkeys.TryParse("F9", out var goLive));
        Assert.Equal(HotkeyKey.F9, goLive.Key);
        Assert.Equal(HotkeyKey.None, goLive.Modifiers);

        Assert.True(StudioHotkeys.TryParse("Ctrl+M", out var mute));
        Assert.Equal(HotkeyKey.M, mute.Key);
        Assert.Equal(HotkeyKey.Control, mute.Modifiers);

        Assert.False(StudioHotkeys.TryParse("not-a-key", out _));
        Assert.False(StudioHotkeys.TryParse("", out _));
        Assert.False(StudioHotkeys.TryValidate("Alt+F4", out var reserved));
        Assert.Contains("reserved", reserved, StringComparison.OrdinalIgnoreCase);
        Assert.False(StudioHotkeys.TryValidate("Ctrl+C", out _));
    }

    [Fact]
    public void Parse_MapsDigitKeysToD0ThroughD9_NotMouseButtons()
    {
        Assert.True(StudioHotkeys.TryParse("Ctrl+1", out var one));
        Assert.Equal(HotkeyKey.D1, one.Key);
        Assert.NotEqual(HotkeyKey.LButton, one.Key);
        Assert.Equal(HotkeyKey.Control, one.Modifiers);

        for (var digit = 0; digit <= 9; digit++)
        {
            Assert.True(StudioHotkeys.TryParse("Ctrl+" + digit, out var chord));
            Assert.Equal(HotkeyKey.D0 + digit, chord.Key);
            Assert.NotEqual((HotkeyKey)digit, chord.Key);
        }
    }

    [Fact]
    public void Dispatcher_IgnoresKeysAfterDispose()
    {
        var commands = new RecordingSessionCommands();
        var dispatcher = new HotkeyDispatcher(StudioHotkeys.CreateDefaults(), commands);
        dispatcher.Dispose();
        Assert.False(dispatcher.TryHandle(HotkeyKey.F9, HotkeyKey.None));
        Assert.Equal(0, commands.GoLiveCount);
    }

    [Fact]
    public void ValidateSet_RejectsDuplicateBindings()
    {
        var hotkeys = StudioHotkeys.CreateDefaults();
        hotkeys.Stop = "F9";
        Assert.False(StudioHotkeys.TryValidateSet(hotkeys, out var error));
        Assert.Contains("different", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Dispatcher_RoutesGoLiveStopMuteLayout()
    {
        var commands = new RecordingSessionCommands();
        var hotkeys = new StudioHotkeys
        {
            GoLive = "F9",
            Stop = "F10",
            Mute = "F8",
            LayoutSwitch = "F7"
        };
        var dispatcher = new HotkeyDispatcher(hotkeys, commands);

        Assert.True(dispatcher.TryHandle(HotkeyKey.F9, HotkeyKey.None));
        Assert.Equal(1, commands.GoLiveCount);

        Assert.True(dispatcher.TryHandle(HotkeyKey.F10, HotkeyKey.None));
        Assert.Equal(1, commands.StopCount);

        Assert.True(dispatcher.TryHandle(HotkeyKey.F8, HotkeyKey.None));
        Assert.Equal(1, commands.MuteToggleCount);

        Assert.True(dispatcher.TryHandle(HotkeyKey.F7, HotkeyKey.None));
        Assert.Equal(1, commands.LayoutSwitchCount);

        Assert.False(dispatcher.TryHandle(HotkeyKey.A, HotkeyKey.None));
        Assert.Equal(1, commands.GoLiveCount);
    }

    [Fact]
    public void LayoutSwitch_CyclesNamedLayouts()
    {
        var next = StudioHotkeys.NextLayout(NamedLayoutKind.Screen);
        Assert.Equal(NamedLayoutKind.ScreenAndCamera, next);
        next = StudioHotkeys.NextLayout(next);
        Assert.Equal(NamedLayoutKind.Camera, next);
        next = StudioHotkeys.NextLayout(next);
        Assert.Equal(NamedLayoutKind.Screen, next);
    }

    [Fact]
    public void RoundTrip_PreferencesStrings()
    {
        var hotkeys = new StudioHotkeys
        {
            GoLive = "Ctrl+L",
            Stop = "Ctrl+Shift+S",
            Mute = "Ctrl+M",
            LayoutSwitch = "Ctrl+1"
        };
        Assert.True(StudioHotkeys.TryParse(hotkeys.GoLive, out _));
        Assert.True(StudioHotkeys.TryParse(hotkeys.Stop, out _));
        Assert.True(StudioHotkeys.TryParse(hotkeys.Mute, out _));
        Assert.True(StudioHotkeys.TryParse(hotkeys.LayoutSwitch, out _));
    }

    private sealed class RecordingSessionCommands : ISessionCommands
    {
        public int GoLiveCount { get; private set; }
        public int StopCount { get; private set; }
        public int MuteToggleCount { get; private set; }
        public int LayoutSwitchCount { get; private set; }

        public void GoLive() => GoLiveCount++;
        public void Stop() => StopCount++;
        public void ToggleMute() => MuteToggleCount++;
        public int SaveReplayCount { get; private set; }
        public int TakeCount { get; private set; }

        public void SwitchLayout() => LayoutSwitchCount++;
        public void SaveReplay() => SaveReplayCount++;
        public void Take() => TakeCount++;
    }
}
