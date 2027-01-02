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
    void SetPhoneMicrophoneMuted(bool muted) { }
    void ApplyLayout(NamedLayoutKind kind);
    void SetPrivacyOff(bool privacyOff);
    RemoteSessionStatus SnapshotStatus();

    /// <summary>
    /// Starts a long-running command ("go-live", "stop", "save-replay"). The task yields null on
    /// success or a plain message on failure. Returns null when the surface runs it synchronously.
    /// </summary>
    Task<string?>? TryBeginCommand(string action) => null;
}

/// <summary>Raised when a remote call cannot reach the WinForms UI thread.</summary>
public sealed class RemoteControlUnavailableException : Exception
{
    public RemoteControlUnavailableException(string message)
        : base(message)
    {
    }
}

/// <summary>Live status snapshot for the remote UI (streaming, 1.6 warning, 4.2 sync, 5.3 session flags).</summary>
public sealed record RemoteSessionStatus(
    bool IsStreaming,
    string StreamStatusPlain,
    string? LoadWarningPlain,
    string MicrophoneSyncPlain,
    string DesktopSyncPlain,
    NamedLayoutKind Layout,
    bool MicrophoneMuted,
    bool DesktopAudioMuted,
    bool PrivacyOff = false,
    bool ReplayEnabled = false,
    bool StudioEnabled = false,
    bool VirtualCameraEnabled = false,
    string? AlsoSendToPlain = null,
    string? UpNextPlain = null,
    bool? PhoneMicrophoneMuted = null,
    bool RecordOnly = false,
    string? ServiceName = null,
    IReadOnlyList<RemoteOutput>? Outputs = null);

/// <summary>State of one output. Both values are fixed words.</summary>
public sealed record RemoteOutput(string Name, string State);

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
    private readonly Action? _saveReplay;
    private readonly Action? _take;
    private readonly Action<bool>? _setPrivacyOff;
    private readonly Func<bool>? _privacyOff;
    private readonly Func<bool>? _replayEnabled;
    private readonly Func<bool>? _studioEnabled;
    private readonly Func<bool>? _virtualCameraEnabled;
    private readonly Func<string?>? _alsoSendToPlain;

    public LocalControlSurface(
        Action goLive,
        Action stop,
        AudioMixer mixer,
        LayoutSession layouts,
        Func<StreamStatus> status,
        Func<string?> loadWarningPlain,
        Action? afterMuteChanged = null,
        Action? afterLayoutChanged = null,
        Action? saveReplay = null,
        Action? take = null,
        Action<bool>? setPrivacyOff = null,
        Func<bool>? privacyOff = null,
        Func<bool>? replayEnabled = null,
        Func<bool>? studioEnabled = null,
        Func<bool>? virtualCameraEnabled = null,
        Func<string?>? alsoSendToPlain = null)
    {
        _goLive = goLive ?? throw new ArgumentNullException(nameof(goLive));
        _stop = stop ?? throw new ArgumentNullException(nameof(stop));
        _mixer = mixer ?? throw new ArgumentNullException(nameof(mixer));
        _layouts = layouts ?? throw new ArgumentNullException(nameof(layouts));
        _status = status ?? throw new ArgumentNullException(nameof(status));
        _loadWarningPlain = loadWarningPlain ?? throw new ArgumentNullException(nameof(loadWarningPlain));
        _afterMuteChanged = afterMuteChanged;
        _afterLayoutChanged = afterLayoutChanged;
        _saveReplay = saveReplay;
        _take = take;
        _setPrivacyOff = setPrivacyOff;
        _privacyOff = privacyOff;
        _replayEnabled = replayEnabled;
        _studioEnabled = studioEnabled;
        _virtualCameraEnabled = virtualCameraEnabled;
        _alsoSendToPlain = alsoSendToPlain;
    }

    /// <summary>Optional awaitable handlers for long-running remote commands.</summary>
    public Func<string, Task<string?>?>? BeginCommand { get; init; }

    public Task<string?>? TryBeginCommand(string action) => BeginCommand?.Invoke(action);

    /// <summary>Whether the browser phone camera is on, so its microphone can be controlled.</summary>
    public Func<bool>? PhoneMicrophoneInUse { get; init; }

    private bool PhoneInUse => PhoneMicrophoneInUse?.Invoke() == true;

    public void SetPhoneMicrophoneMuted(bool muted)
    {
        _mixer.Phone.IsMuted = muted;
        _afterMuteChanged?.Invoke();
    }

    public void GoLive() => _goLive();

    public void Stop() => _stop();

    // Microphones the hotkey muted, and the change counts right after, so any manual change voids it.
    private (bool Mic, bool Phone, int MicChanges, int PhoneChanges)? _hotkeyMuted;

    public void ToggleMute()
    {
        var (mic, phone) = (_mixer.Microphone, _mixer.Phone);
        var remembered = _hotkeyMuted is { } m && m.MicChanges == mic.MuteChanges && m.PhoneChanges == phone.MuteChanges
            ? _hotkeyMuted
            : null;
        _hotkeyMuted = null;

        if (!PhoneInUse && remembered is null)
        {
            SetMicrophoneMuted(!mic.IsMuted);
            return;
        }

        if (remembered is { } restore)
        {
            // Restore only what the hotkey muted, so a microphone muted by hand stays muted.
            if (restore.Phone) phone.IsMuted = false;
            SetMicrophoneMuted(restore.Mic ? false : mic.IsMuted);
        }
        else if (mic.IsMuted && phone.IsMuted)
        {
            phone.IsMuted = false;
            SetMicrophoneMuted(false);
        }
        else
        {
            var (muteMic, mutePhone) = (!mic.IsMuted, !phone.IsMuted);
            phone.IsMuted = true;
            mic.IsMuted = true;
            _hotkeyMuted = (muteMic, mutePhone, mic.MuteChanges, phone.MuteChanges);
            _afterMuteChanged?.Invoke();
        }
    }

    public void SaveReplay() => _saveReplay?.Invoke();

    public void Take() => _take?.Invoke();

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

    /// <summary>Optional host handler for the next-layout hotkey.</summary>
    public Func<Action?>? NextLayout { get; init; }

    /// <summary>Optional host handler for a chosen layout. Returns true when the host handled it.</summary>
    public Func<NamedLayoutKind, bool>? ChooseLayout { get; init; }

    /// <summary>Optional name of the layout waiting in studio mode.</summary>
    public Func<string?>? UpNext { get; init; }

    public void SwitchLayout()
    {
        if (NextLayout?.Invoke() is { } next) next();
        else ApplyLayout(StudioHotkeys.NextLayout(_layouts.Current));
    }

    public void ApplyLayout(NamedLayoutKind kind)
    {
        if (ChooseLayout?.Invoke(kind) == true) return;
        _layouts.Apply(kind);
        _afterLayoutChanged?.Invoke();
    }

    public void SetPrivacyOff(bool privacyOff) => _setPrivacyOff?.Invoke(privacyOff);

    /// <summary>Optional host additions to each snapshot.</summary>
    public Func<RemoteSessionStatus, RemoteSessionStatus>? Describe { get; init; }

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

        var snapshot = new RemoteSessionStatus(
            IsStreaming: streaming,
            StreamStatusPlain: streamPlain,
            LoadWarningPlain: _loadWarningPlain(),
            MicrophoneSyncPlain: _mixer.Microphone.SyncStatusPlain,
            DesktopSyncPlain: _mixer.Desktop.SyncStatusPlain,
            Layout: _layouts.Current,
            MicrophoneMuted: _mixer.Microphone.IsMuted,
            DesktopAudioMuted: _mixer.Desktop.IsMuted,
            PrivacyOff: _privacyOff?.Invoke() ?? false,
            ReplayEnabled: _replayEnabled?.Invoke() ?? false,
            StudioEnabled: _studioEnabled?.Invoke() ?? false,
            VirtualCameraEnabled: _virtualCameraEnabled?.Invoke() ?? false,
            AlsoSendToPlain: _alsoSendToPlain?.Invoke(),
            UpNextPlain: UpNext?.Invoke(),
            PhoneMicrophoneMuted: PhoneInUse ? _mixer.Phone.IsMuted : null);
        return Describe?.Invoke(snapshot) ?? snapshot;
    }
}
