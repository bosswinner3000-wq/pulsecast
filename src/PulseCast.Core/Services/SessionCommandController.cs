using PulseCast.App.Capture;

namespace PulseCast.App.Services;

/// <summary>What <see cref="SessionCommandController"/> needs from its host screen.</summary>
internal interface ISessionCommandView
{
    bool IsClosed { get; }
    bool StudioModeOn { get; }
    string? AlsoSendTo { get; }
    Task StartStreamAsync();
    void ShowStatusText(string text);
    void ShowActivity(string text);
    void SyncReplayAndVirtualCamera();
    void RefreshSaveReplayState();
    void RefreshLayoutAndStudio();
    void RefreshStudio();

    /// <summary>Runs <paramref name="action"/> now on the UI thread, or posts it there from another thread.</summary>
    void RunOnUiThread(Action action);
    void SyncMute();
    void SyncLayout();
}

/// <summary>
/// Hotkey and remote commands for one session, independent of any UI toolkit.
/// Remote calls reach it through an <see cref="IUiThreadDispatcher"/>.
/// </summary>
internal sealed partial class SessionCommandController
{
    private const string LayoutLookPrefix = CameraLayoutController.LayoutLookPrefix;

    private readonly StreamService _service;
    private readonly StreamSessionController _session;
    private readonly ISessionCommandView _view;
    private HotkeyDispatcher? _hotkeys;

    public SessionCommandController(StreamService service, StreamSessionController session, ISessionCommandView view)
    {
        _service = service;
        _session = session;
        _view = view;
        Surface = new LocalControlSurface(
            goLive: GoLive,
            stop: Stop,
            mixer: service.Mixer,
            layouts: service.Layouts,
            status: () => service.Status,
            loadWarningPlain: session.CurrentLoadWarning,
            afterMuteChanged: () => view.RunOnUiThread(view.SyncMute),
            afterLayoutChanged: () => view.RunOnUiThread(view.SyncLayout),
            saveReplay: () => _ = SaveReplayAsync(),
            take: Take,
            setPrivacyOff: privacyOff => view.RunOnUiThread(() => SetPrivacyOff(privacyOff)),
            privacyOff: () => service.Studio.IsPrivacyCoverVisible || service.Preview.IsPrivacyCoverVisible,
            replayEnabled: () => service.Replay.IsEnabled,
            studioEnabled: () => service.Studio.IsEnabled,
            virtualCameraEnabled: () => service.VirtualCamera.IsEnabled,
            alsoSendToPlain: () => view.AlsoSendTo)
        {
            BeginCommand = BeginRemoteCommand,
            PhoneMicrophoneInUse = () => service.PhoneCamera.IsRunning,
            NextLayout = () => NextLayoutHandler,
            ChooseLayout = kind => LayoutHandler?.Invoke(kind) == true,
            UpNext = () => UpNextName?.Invoke(),
            Describe = DescribeForRemote
        };
    }

    public ILocalControlSurface Surface { get; }

    /// <summary>Optional host handlers, so remote and hotkey commands take the same path as the host's buttons.</summary>
    public Action? HideHandler { get; init; }
    public Func<Task>? StopHandler { get; init; }
    public Action? NextLayoutHandler { get; init; }
    public Func<NamedLayoutKind, bool>? LayoutHandler { get; init; }
    public Func<string?>? UpNextName { get; init; }

    /// <summary>Optional check that something worth showing is staged.</summary>
    public Func<bool>? CanTake { get; init; }

    public bool ReplaySaveInFlight { get; private set; }

    /// <summary>Applies typed bindings. Blank ones use the default; an invalid set turns hotkeys off.</summary>
    public void ConfigureHotkeys(StudioHotkeys typed)
    {
        var defaults = StudioHotkeys.CreateDefaults();
        var hotkeys = new StudioHotkeys
        {
            GoLive = OrDefault(typed.GoLive, defaults.GoLive),
            Stop = OrDefault(typed.Stop, defaults.Stop),
            Mute = OrDefault(typed.Mute, defaults.Mute),
            LayoutSwitch = OrDefault(typed.LayoutSwitch, defaults.LayoutSwitch),
            SaveReplay = OrDefault(typed.SaveReplay, defaults.SaveReplay),
            Take = OrDefault(typed.Take, defaults.Take)
        };
        DisableHotkeys();
        if (StudioHotkeys.TryValidateSet(hotkeys, out _))
        {
            _hotkeys = new HotkeyDispatcher(hotkeys, Surface);
        }

        static string OrDefault(string? value, string fallback) =>
            string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
    }

    public void DisableHotkeys()
    {
        _hotkeys?.Dispose();
        _hotkeys = null;
    }

    public bool TryHandleHotkey(HotkeyKey key, HotkeyKey modifiers) => _hotkeys?.TryHandle(key, modifiers) ?? false;

    public void ApplyReplayAndVirtualCamera(bool replayOn, int replaySeconds, bool virtualCameraOn)
    {
        if (replayOn)
        {
            _service.Replay.Enable(replaySeconds);
        }
        else
        {
            _service.Replay.Disable();
        }

        if (virtualCameraOn)
        {
            _service.VirtualCamera.Enable();
            _ = _service.VirtualCamera.TryStart(out _);
        }
        else
        {
            _service.VirtualCamera.Disable();
        }
    }

    public async Task<bool> SaveReplayAsync()
    {
        if (ReplaySaveInFlight)
        {
            return false;
        }

        _view.SyncReplayAndVirtualCamera();
        _replayError = null;
        ReplaySaveInFlight = true;
        _view.RefreshSaveReplayState();
        _view.ShowStatusText("Saving replay…");
        try
        {
            var result = await Task.Run(() =>
            {
                var ok = _service.Replay.TrySaveReplay(out var savedPath, out var saveError);
                return (ok, savedPath, saveError);
            }).ConfigureAwait(true);

            _replayError = result.saveError;
            if (_view.IsClosed)
            {
                return result.ok;
            }

            ShowReplayResult(result.ok
                ? "Saved replay: " + result.savedPath
                : string.IsNullOrWhiteSpace(result.saveError) ? "Could not save replay." : result.saveError);
            return result.ok;
        }
        catch (Exception)
        {
            if (!_view.IsClosed)
            {
                ShowReplayResult("Could not save replay.");
            }

            return false;
        }
        finally
        {
            ReplaySaveInFlight = false;
            if (!_view.IsClosed)
            {
                _view.RefreshSaveReplayState();
            }
        }
    }

    public void Take() => TryTake();

    private bool TryTake()
    {
        if (!_view.StudioModeOn)
        {
            _view.ShowStatusText("Studio mode is off — turn it on in Advanced before Take.");
            return false;
        }

        if (CanTake?.Invoke() == false || !_service.Studio.Take(out var applied))
        {
            _view.ShowStatusText("Nothing is staged in Studio Preview to take.");
            _view.RefreshStudio();
            return false;
        }

        if (!string.IsNullOrWhiteSpace(applied) && applied.StartsWith(LayoutLookPrefix, StringComparison.Ordinal))
        {
            var look = applied[LayoutLookPrefix.Length..];
            var entry = NamedLayoutCatalog.Entries.FirstOrDefault(
                e => string.Equals(e.DisplayName, look, StringComparison.OrdinalIgnoreCase));
            if (entry is not null)
            {
                _service.Studio.ApplyTaken(() => _service.Layouts.Apply(entry.Kind));
            }
        }

        _view.RefreshLayoutAndStudio();
        _view.ShowActivity("Took studio preview to program.");
        return true;
    }

    private void ShowReplayResult(string message)
    {
        _view.ShowActivity(message);
        _view.ShowStatusText(message);
    }

    private void GoLive()
    {
        if (_session.CanStart && !_session.StartRequested)
        {
            _ = _view.StartStreamAsync();
        }
    }

    private void Stop()
    {
        if (_session.CanStop)
        {
            _ = StopSession();
        }
    }

    private Task StopSession() => StopHandler?.Invoke() ?? _session.StopAsync();

    private void SetPrivacyOff(bool privacyOff)
    {
        if (!privacyOff)
        {
            _view.ShowActivity("Privacy stays off until the next Go live.");
            return;
        }

        // A cover left from idle must not swallow a request to end a session that is starting.
        if (!_service.Preview.IsPrivacyCoverVisible || _session.IsBusy)
        {
            if (HideHandler is not null) HideHandler();
            else _view.ShowActivity(_session.TurnPrivacyOff());
        }
        else
        {
            // A restore still waiting to lift the cover must give up.
            _session.KeepCovered();
        }
    }

    // Remote outcomes use fixed wording so paths and destination details stay on the PC.
    private Task<string?>? BeginRemoteCommand(string action) => action switch
    {
        "go-live" => GoLiveFromRemoteAsync(),
        "stop" => StopFromRemoteAsync(),
        "save-replay" => SaveReplayFromRemoteAsync(),
        "take" => Task.FromResult(TakeFromRemote()),
        _ => null
    };

    private async Task<string?> GoLiveFromRemoteAsync()
    {
        if (_session.StartRequested || _session.IsActive)
        {
            return "PulseCast is already starting or streaming.";
        }

        if (!_session.CanStart)
        {
            return "PulseCast is not ready to go live. Check the setup on the PC.";
        }

        var start = _view.StartStreamAsync();
        var generation = _session.Generation;
        await start.ConfigureAwait(true);
        if (generation != _session.Generation)
        {
            return "Going live was cancelled on the PC.";
        }

        return _session.IsActive ? null : "PulseCast could not go live. Check the PC for details.";
    }

    private async Task<string?> StopFromRemoteAsync()
    {
        if (!_session.CanStop && _session.StopInFlight.IsCompleted)
        {
            return null;
        }

        await (_session.CanStop ? StopSession() : _session.StopInFlight).ConfigureAwait(true);
        return _session.IsActive ? "PulseCast could not stop the stream. Check the PC." : null;
    }

    private async Task<string?> SaveReplayFromRemoteAsync()
    {
        if (ReplaySaveInFlight)
        {
            return "A replay is already being saved.";
        }

        if (await SaveReplayAsync().ConfigureAwait(true))
        {
            return null;
        }

        return ReplayFailure();
    }
}
