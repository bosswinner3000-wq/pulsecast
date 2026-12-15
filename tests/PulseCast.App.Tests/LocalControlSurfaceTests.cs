using PulseCast.App.Capture;
using PulseCast.App.Services;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Milestone 5.4: reusable local control surface for hotkeys / remote / other UIs.</summary>
public class LocalControlSurfaceTests
{
    [Fact]
    public void Snapshot_ReportsStreamingMuteLayoutAndSync()
    {
        var mixer = new AudioMixer();
        mixer.Microphone.IsMuted = true;
        mixer.Desktop.IsMuted = false;
        mixer.Microphone.SetMeasuredSkewMs(0);
        mixer.Desktop.SetMeasuredSkewMs(42);

        var layouts = new LayoutSession(new PreviewLayerGraph());
        layouts.Apply(NamedLayoutKind.Camera);

        var surface = new LocalControlSurface(
            goLive: () => { },
            stop: () => { },
            mixer,
            layouts,
            status: () => StreamStatus.Running,
            loadWarningPlain: () => "Your PC is falling behind — try Lower video quality.");

        var snap = surface.SnapshotStatus();
        Assert.True(snap.IsStreaming);
        Assert.Equal("Streaming", snap.StreamStatusPlain);
        Assert.Contains("falling behind", snap.LoadWarningPlain, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("In sync", snap.MicrophoneSyncPlain);
        Assert.Contains("Desktop about 42 ms late", snap.DesktopSyncPlain, StringComparison.Ordinal);
        Assert.Equal(NamedLayoutKind.Camera, snap.Layout);
        Assert.True(snap.MicrophoneMuted);
        Assert.False(snap.DesktopAudioMuted);
    }

    [Fact]
    public void Snapshot_WhenStopped_HasNoLoadWarningSlotFilledUnlessProvided()
    {
        var surface = new LocalControlSurface(
            goLive: () => { },
            stop: () => { },
            new AudioMixer(),
            new LayoutSession(new PreviewLayerGraph()),
            status: () => StreamStatus.Stopped,
            loadWarningPlain: () => null);

        var snap = surface.SnapshotStatus();
        Assert.False(snap.IsStreaming);
        Assert.Equal("Not streaming", snap.StreamStatusPlain);
        Assert.Null(snap.LoadWarningPlain);
    }

    [Fact]
    public void Commands_MuteMicDesktop_ApplyLayout_AndGoLiveStop()
    {
        var mixer = new AudioMixer();
        var layouts = new LayoutSession(new PreviewLayerGraph());
        layouts.Apply(NamedLayoutKind.Screen);
        var goLive = 0;
        var stop = 0;

        var surface = new LocalControlSurface(
            goLive: () => goLive++,
            stop: () => stop++,
            mixer,
            layouts,
            status: () => StreamStatus.Stopped,
            loadWarningPlain: () => null);

        surface.GoLive();
        surface.Stop();
        Assert.Equal(1, goLive);
        Assert.Equal(1, stop);

        surface.SetMicrophoneMuted(true);
        surface.SetDesktopAudioMuted(true);
        Assert.True(mixer.Microphone.IsMuted);
        Assert.True(mixer.Desktop.IsMuted);

        surface.SetMicrophoneMuted(false);
        Assert.False(mixer.Microphone.IsMuted);

        surface.ApplyLayout(NamedLayoutKind.ScreenAndCamera);
        Assert.Equal(NamedLayoutKind.ScreenAndCamera, layouts.Current);

        surface.SwitchLayout();
        Assert.Equal(NamedLayoutKind.Camera, layouts.Current);

        surface.ToggleMute();
        Assert.True(mixer.Microphone.IsMuted);
    }

    [Fact]
    public void Implements_ISessionCommands_ForHotkeyReuse()
    {
        ISessionCommands commands = new LocalControlSurface(
            goLive: () => { },
            stop: () => { },
            new AudioMixer(),
            new LayoutSession(new PreviewLayerGraph()),
            status: () => StreamStatus.Stopped,
            loadWarningPlain: () => null);

        Assert.NotNull(commands);
    }
}
