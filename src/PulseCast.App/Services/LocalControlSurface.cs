using PulseCast.App.Capture;

namespace PulseCast.App.Services;

/// <summary>
/// Milestone 5.4 reusable local control interface — hotkeys, PulseCast Remote, and later surfaces.
/// Extends the 5.3 <see cref="ISessionCommands"/> set with mic/desktop mute, layout apply, and status.
/// </summary>
public interface ILocalControlSurface : ISessionCommands
{
    void SetMicrophoneMuted(bool muted);
    void SetDesktopAudioMuted(bool muted);
    void ApplyLayout(NamedLayoutKind kind);
    RemoteSessionStatus SnapshotStatus();
}

/// <summary>Live status snapshot for the remote UI (streaming, 1.6 warning, 4.2 sync).</summary>
public sealed record RemoteSessionStatus(
    bool IsStreaming,
    string StreamStatusPlain,
    string? LoadWarningPlain,
    string MicrophoneSyncPlain,
    string DesktopSyncPlain,
    NamedLayoutKind Layout,
    bool MicrophoneMuted,
    bool DesktopAudioMuted);

/// <summary>Default PC-side control surface backed by mixer, layouts, and session start/stop.</summary>
public sealed class LocalControlSurface : ILocalControlSurface
{
    private readonly Action _goLive;
    private readonly Action _stop;
    private readonly AudioMixer _mixer;
    private readonly LayoutSession _layouts;
    private readonly Func<StreamStatus> _status;
    private readonly Func<string?> _loadWarningPlain;
    private readonly Action? _afterMuteChanged;
    private readonly Action? _afterLayoutChanged;

    public LocalControlSurface(
        Action goLive,
        Action stop,
        AudioMixer mixer,
        LayoutSession layouts,
        Func<StreamStatus> status,
        Func<string?> loadWarningPlain,
        Action? afterMuteChanged = null,
        Action? afterLayoutChanged = null)
    {
        _goLive = goLive ?? throw new ArgumentNullException(nameof(goLive));
        _stop = stop ?? throw new ArgumentNullException(nameof(stop));
        _mixer = mixer ?? throw new ArgumentNullException(nameof(mixer));
        _layouts = layouts ?? throw new ArgumentNullException(nameof(layouts));
        _status = status ?? throw new ArgumentNullException(nameof(status));
        _loadWarningPlain = loadWarningPlain ?? throw new ArgumentNullException(nameof(loadWarningPlain));
        _afterMuteChanged = afterMuteChanged;
        _afterLayoutChanged = afterLayoutChanged;
    }

    public void GoLive() => _goLive();

    public void Stop() => _stop();

    public void ToggleMute() => SetMicrophoneMuted(!_mixer.Microphone.IsMuted);

    public void SetMicrophoneMuted(bool muted)
    {
        _mixer.Microphone.IsMuted = muted;
        _afterMuteChanged?.Invoke();
    }

    public void SetDesktopAudioMuted(bool muted)
    {
        _mixer.Desktop.IsMuted = muted;
        _afterMuteChanged?.Invoke();
    }

    public void SwitchLayout() => ApplyLayout(StudioHotkeys.NextLayout(_layouts.Current));

    public void ApplyLayout(NamedLayoutKind kind)
    {
        _layouts.Apply(kind);
        _afterLayoutChanged?.Invoke();
    }

    public RemoteSessionStatus SnapshotStatus()
    {
        var status = _status();
        var streaming = status is StreamStatus.Starting or StreamStatus.Running or StreamStatus.Reconnecting;
        var streamPlain = status switch
        {
            StreamStatus.Running => "Streaming",
            StreamStatus.Starting => "Starting",
            StreamStatus.Reconnecting => "Reconnecting",
            StreamStatus.Failed => "Failed",
            _ => "Not streaming"
        };

        return new RemoteSessionStatus(
            IsStreaming: streaming,
            StreamStatusPlain: streamPlain,
            LoadWarningPlain: _loadWarningPlain(),
            MicrophoneSyncPlain: _mixer.Microphone.SyncStatusPlain,
            DesktopSyncPlain: _mixer.Desktop.SyncStatusPlain,
            Layout: _layouts.Current,
            MicrophoneMuted: _mixer.Microphone.IsMuted,
            DesktopAudioMuted: _mixer.Desktop.IsMuted);
    }
}
