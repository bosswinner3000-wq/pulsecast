using System.Diagnostics;
using PulseCast.App.Capture;
using PulseCast.App.Capture.Phone;
using PulseCast.App.Models;
using PulseCast.App.Services;
using PulseCast.Studio.Mvvm;

namespace PulseCast.Studio.ViewModels;

/// <summary>Services for remote, updates, reports, and licenses. Tests replace them.</summary>
internal sealed class AdvancedHost
{
    public QuietUpdater? Updater { get; init; }
    public Func<bool> OpenReports { get; init; } = () => new LocalReports(LocalReports.DefaultFolder).TryOpenFolder();
    public Func<LicenseSet?> LoadLicenses { get; init; } = LicenseSource.Load;
    public Func<string, bool> Copy { get; init; } = text => Try(() => System.Windows.Clipboard.SetText(text));
    public Func<Uri, bool> OpenLink { get; init; } = uri => Try(() => Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true })?.Dispose());
    /// <summary>Null binds the PC's local network address.</summary>
    public string? RemoteBindAddress { get; init; }
    public int RemotePort { get; init; } = LocalLanHttpServer.DefaultPort;

    private static bool Try(Action action)
    {
        try { action(); return true; }
        catch (Exception) { return false; }
    }
}

/// <summary>Remote, replay, studio mode, hotkeys, updates, reports, and licenses.</summary>
public sealed partial class ShellViewModel : ISessionCommandView
{
    private SessionCommandController _commands = null!;
    private CameraLayoutController _layoutChoices = null!;
    private int _uiThread;
    private bool _remoteOpen;
    private bool _licensesOpen;

    public RemoteViewModel Remote { get; private set; } = null!;
    public AdvancedViewModel Advanced { get; private set; } = null!;
    public StudioModeViewModel UpNext { get; private set; } = null!;
    public MaintenanceViewModel Maintenance { get; private set; } = null!;
    public LicensesViewModel Licenses { get; private set; } = null!;
    public RelayCommand CloseOverlay { get; private set; } = null!;
    public RelayCommand OpenLicenses { get; private set; } = null!;

    internal SessionCommandController Commands => _commands;

    public bool IsRemoteOpen => _remoteOpen;
    public bool IsLicensesOpen => _licensesOpen;
    public bool IsOverlayOpen => _remoteOpen || _licensesOpen;
    public bool IsSettingsEnabled => !_licensesOpen;

    private void ConnectAdvanced(StreamPreferences loaded)
    {
        var host = _host.Advanced;
        _uiThread = Environment.CurrentManagedThreadId;
        _commands = new SessionCommandController(_service, _session, this)
        {
            HideHandler = Hide,
            StopHandler = StopAsync,
            NextLayoutHandler = NextLayout,
            LayoutHandler = StageFromRemote,
            UpNextName = () => _isStudioModeOn ? UpNext.Staged?.DisplayName : null,
            // Live frames also fill the studio slot; only a staged layout changes what viewers see.
            CanTake = () => UpNext.HasNext,
            Destination = () => _settings.Destination
        };
        _layoutChoices = CameraLayout;
        var config = StreamConfig.FromPreferences(loaded);
        _isReplayOn = config.ReplayBufferEnabled;
        _isStudioModeOn = config.StudioModeEnabled;

        Advanced = new AdvancedViewModel(config, ApplyAdvanced);
        UpNext = new StudioModeViewModel(_service, _layoutChoices, () => _hidden, config.StudioTransition);
        Remote = new RemoteViewModel(
            new RemoteHost(_commands.Surface, () => new BoundedUiDispatcher(_host.Post), host.RemoteBindAddress, host.RemotePort),
            ShowCommandNotice, host.Copy);
        Maintenance = new MaintenanceViewModel(host.Updater, () => _session.BlocksUpdate || _commands.ReplaySaveInFlight, _host.Post, host.OpenReports);
        Maintenance.Watch(_session);
        Licenses = new LicensesViewModel(host.LoadLicenses, host.OpenLink);

        SaveReplay = RelayCommand.Async(_commands.SaveReplayAsync, () => _isReplayOn && !_commands.ReplaySaveInFlight);
        ShowThisNow = new RelayCommand(_commands.Take, () => _isStudioModeOn && UpNext.HasNext);
        OpenRemote = new RelayCommand(() => SetOverlay(remote: true, licenses: false));
        OpenLicenses = new RelayCommand(() => SetOverlay(remote: false, licenses: true), () => Licenses.IsAvailable);
        CloseOverlay = new RelayCommand(() =>
        {
            if (Confirmation.IsOpen) CancelConfirmation();
            else if (IsOverlayOpen) SetOverlay(false, false);
            else CloseSettings.Execute(null);
        });
        UpNext.Changed += ShowThisNow.RaiseCanExecuteChanged;
        UpNext.Changed += () => SourcePanel.ShowStaged(UpNext.Staged);
        SourcePanel.LayoutChosen += UpNext.Refresh;

        ApplyAdvanced();
        _layoutChoices.ApplyStudioMode(_isStudioModeOn, loaded.StudioTransition, null);
    }

    private void SetOverlay(bool remote, bool licenses)
    {
        _remoteOpen = remote;
        Remote.HideAgain();
        Remote.Refresh();
        _licensesOpen = licenses;
        RaiseAll(nameof(IsRemoteOpen), nameof(IsLicensesOpen), nameof(IsOverlayOpen), nameof(IsSettingsEnabled), nameof(IsShellEnabled));
    }

    private void ApplyAdvanced()
    {
        if (_closed) return;
        // The virtual camera is held until after 1.0; a saved value only passes through.
        _commands.ApplyReplayAndVirtualCamera(_isReplayOn, Advanced.ReplaySeconds, virtualCameraOn: false);
        _commands.ConfigureHotkeys(Advanced.ActiveHotkeys);
        SaveReplay.RaiseCanExecuteChanged();
    }

    private void StudioModeChanged()
    {
        if (_closed) return;
        _layoutChoices.ApplyStudioMode(_isStudioModeOn, UpNext.Transition, null);
        UpNext.Refresh();
    }

    private StreamConfig WithAdvanced(StreamConfig config)
    {
        if (Advanced is null) return config;
        config.ReplayBufferEnabled = _isReplayOn;
        config.StudioModeEnabled = _isStudioModeOn;
        config.StudioTransition = UpNext.Chosen;
        Advanced.ApplyTo(config);
        return WithSound(config);
    }

    /// <summary>Applies a layout, or puts it up next in studio mode. For any layout picker.</summary>
    internal void ChooseLayout(NamedLayoutKind kind)
    {
        var entry = NamedLayoutCatalog.Get(kind);
        if (_isStudioModeOn) UpNext.Stage(entry);
        else _layoutChoices.ChooseLayout(entry, studioModeOn: false);
    }

    private bool StageFromRemote(NamedLayoutKind kind)
    {
        if (!_isStudioModeOn) return false;
        ChooseLayout(kind);
        ShowCommandNotice($"Up next: {NamedLayoutCatalog.Get(kind).DisplayName}.");
        return true;
    }

    private void NextLayout()
    {
        var next = StudioHotkeys.NextLayout((_isStudioModeOn ? UpNext.Staged?.Kind : null) ?? _service.Layouts.Current);
        _commands.Surface.ApplyLayout(next);
    }

    /// <summary>Runs a window shortcut. Shortcuts rest while a panel covers the window.</summary>
    internal bool TryHotkey(HotkeyKey key, HotkeyKey modifiers) =>
        !_closed && IsShellEnabled && _commands.TryHandleHotkey(key, modifiers);

    private string? _commandNotice;
    private bool _wasRunning;

    private void ShowCommandNotice(string text)
    {
        _commandNotice = text;
        ShowNotice(text);
    }

    private void AdvancedSessionChanged()
    {
        if (UpNext is null) return;
        // A passing command message should not outlive the session it described.
        if (((_wasRunning && !IsRunning) || (_hidden && IsRunning)) && _commandNotice is not null && _notice == _commandNotice)
        {
            _notice = _commandNotice = null;
            UpdateStatus();
        }

        _wasRunning = IsRunning;
        Remote.SetLive(IsRunning);
        SourcePanel.SetLive(IsRunning);
        UpNext.Refresh();
        Maintenance.Refresh();
    }

    private void CloseAdvanced()
    {
        Maintenance.NoteClosing();
        _commands.DisableHotkeys();
        Remote.Stop();
    }

    private string LayoutNotice()
    {
        var name = $"Layout: {_service.Layouts.CurrentDisplayName}.";
        return _service.Layouts.HonestyNote is LayoutSession.ScreenAndCameraWaitingHonesty or LayoutSession.CameraWaitingHonesty
            ? name + " No camera is connected."
            : name;
    }

    private string PlainCommandText(string text) => text switch
    {
        _ when text.StartsWith("Studio mode is off", StringComparison.Ordinal) => "Turn on studio mode in Settings under Advanced first.",
        _ when text.StartsWith("Nothing is staged", StringComparison.Ordinal) => "Choose a layout under Up next first.",
        _ when text.StartsWith("Replay buffer is off", StringComparison.Ordinal) => "Turn on replay in Settings under Advanced first.",
        _ when text.StartsWith("Replay buffer is empty", StringComparison.Ordinal) => _hidden
            ? "There is no replay to save while everything is hidden."
            : IsRunning ? "There is no replay to save yet." : "Start streaming or recording to save a replay.",
        "Took studio preview to program." => "Now showing. " + LayoutNotice(),
        "Privacy stays off until the next Go live." => "Everything stays hidden until you start again.",
        _ => PlainMessages.Command(text)
    };

    bool ISessionCommandView.IsClosed => _closed;
    bool ISessionCommandView.StudioModeOn => _isStudioModeOn;
    string? ISessionCommandView.AlsoSendTo => HasAlso ? AlsoSendTo : null;
    Task ISessionCommandView.StartStreamAsync() => IsRunning || _stopping ? Task.CompletedTask : ToggleSessionAsync();
    void ISessionCommandView.ShowStatusText(string text) => ShowCommandNotice(PlainCommandText(text));
    void ISessionCommandView.ShowActivity(string text) => ShowCommandNotice(PlainCommandText(text));
    void ISessionCommandView.SyncReplayAndVirtualCamera() { }
    void ISessionCommandView.RefreshSaveReplayState()
    {
        SaveReplay.RaiseCanExecuteChanged();
        Maintenance.Refresh();
    }
    void ISessionCommandView.RefreshLayoutAndStudio() => UpNext.Refresh();
    void ISessionCommandView.RefreshStudio() => UpNext.Refresh();
    void ISessionCommandView.SyncMute()
    {
        Sound.Refresh();
        ShowCommandNotice($"Microphone {(_service.Mixer.Microphone.IsMuted ? "muted" : "on")}, computer sound {(_service.Mixer.Desktop.IsMuted ? "muted" : "on")}"
            + (_service.PhoneCamera.IsRunning ? $", phone microphone {(_service.Mixer.Phone.IsMuted ? "muted" : "on")}." : "."));
    }
    void ISessionCommandView.SyncLayout() => ShowCommandNotice(LayoutNotice());
    void ISessionCommandView.RunOnUiThread(Action action)
    {
        if (Environment.CurrentManagedThreadId == _uiThread) action();
        else _host.Post(() => { if (!_closed) action(); });
    }
}
