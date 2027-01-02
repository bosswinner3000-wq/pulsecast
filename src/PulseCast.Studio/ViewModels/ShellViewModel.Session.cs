using System.Collections.ObjectModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using PulseCast.App.Capture;
using PulseCast.App.Capture.Wgc;
using PulseCast.App.Models;
using PulseCast.App.Services;
using PulseCast.App.Validation;
using PulseCast.Studio.Mvvm;

namespace PulseCast.Studio.ViewModels;

internal sealed record PickedSource(CaptureSourceSelection Selection, CaptureSourceChoice? Source);

/// <summary>What the window supplies to the view model.</summary>
internal sealed class SessionHost
{
    public required Action<Action> Post { get; init; }
    public required Func<Task<PickedSource>> PickSource { get; init; }
    public Func<bool> CaptureSupported { get; init; } = WgcCapability.IsSupported;
    public AdvancedHost Advanced { get; init; } = new();
    public bool SaveLayouts { get; init; }
    public bool OpenGuideOnFirstRun { get; init; }

    /// <summary>Shows the local test destination, test pattern, and certificate switch.</summary>
    public bool DeveloperOptions { get; init; }

    internal static bool DeveloperOptionsRequested =>
        Environment.GetEnvironmentVariable("PULSECAST_DEV_OPTIONS") == "1";
}

public sealed record QualityChoice(int Kbps, string Label)
{
    public override string ToString() => Label;
}

public sealed partial class ShellViewModel : IStreamSessionView
{
    internal const string ScreenInput = "Your screen";
    internal const string TestInput = "Test pattern";

    private readonly StreamService _service;
    private readonly SessionHost _host;
    private readonly PreferencesSession _preferences = new();
    private readonly StreamSessionController _session;
    private readonly OutputSettings _settings;
    private readonly SessionEvents _events;

    private CaptureSourceChoice? _source;
    private string? _sourceName;
    private string _sourceLabel = "No screen chosen";
    private bool _picking;
    private bool _rememberKey;
    private bool _rememberAlsoKey;
    private string _bitrateText;
    private bool _canStart;
    private bool _canStop;
    private bool _editing = true;
    private bool _stopping;
    private bool _hidden;
    private bool _closed;
    private string _statusCore = string.Empty;
    private string? _notice;
    private string? _saveNotice;
    private string? _noticeBeforeSave;
    private const int PresetQualities = 5;
    private string _activity = string.Empty;
    private string _badge = string.Empty;
    private string _laneStatus = string.Empty;
    private HealthView _health = HealthView.Clear;
    private Task? _shutdown;

    internal ShellViewModel(StreamService service, SessionHost host)
    {
        _service = service;
        _host = host;
        CreateShellCommands();
        GoLive = RelayCommand.Async(ToggleSessionAsync, () => IsRunning ? _canStop && !_stopping : _canStart && !_stopping);
        HideEverything = new RelayCommand(Hide, () => !_hidden);
        PickScreen = RelayCommand.Async(PickScreenAsync, () => _editing && !_picking && UsesScreen);
        LowerQuality = new RelayCommand(ApplyStepDown, () => _health.StepDownEnabled);

        var loaded = PreferencesSession.UseBoundTargets(_preferences.Load());
        _settings = new OutputSettings(loaded.Preferences);
        // The bundled FFmpeg ignores a certificate file and no field edits it, so a saved one is dropped.
        _settings.TlsCaFilePath = string.Empty;
        if (!host.DeveloperOptions) HideDeveloperOptions(loaded.Preferences);
        _bitrateText = _settings.BitrateKbps.ToString(CultureInfo.InvariantCulture);
        _isAdvancedOpen = loaded.Preferences.AdvancedSettingsVisible;
        _rememberKey = loaded.Preferences.SaveKeyForReuse;
        _rememberAlsoKey = loaded.Preferences.SaveAlsoKeyForReuse;
        BindKeysToServers(loaded);
        var restored = _preferences.RestoreKeys(loaded);
        _settings.StreamKey = restored.PrimaryKey ?? string.Empty;
        _settings.AlsoStreamKey = restored.AlsoKey ?? string.Empty;
        var restoredNotice = restored.Notice?.StartsWith("Loaded preferences", StringComparison.Ordinal) == true ? null : restored.Notice;
        _notice = restoredNotice ?? loaded.Notice;

        ConnectSourcesAndSound(loaded);
        EnsureQualityChoice();

        _session = new StreamSessionController(_service, _preferences, this, host.CaptureSupported);
        _events = new SessionEvents(_service, host.Post,
            status => ApplyStatus(_session.DescribeStatus(status, StreamKey)), ApplyHealth, RefreshLanes);
        ConnectAdvanced(loaded.Preferences);
        ConnectParity();
        ConnectSafety();
        _service.PreviewEnded += OnPreviewEnded;
        RefreshReadiness();
        RefreshLanes();
    }

    public RelayCommand GoLive { get; }
    public RelayCommand HideEverything { get; }
    public RelayCommand PickScreen { get; }
    public RelayCommand LowerQuality { get; }

    internal PreviewFrameSlot Preview => IsVerticalPreview ? _service.VerticalPreview : _service.Preview;
    internal Task StopInFlight => _session.StopInFlight;

    private static readonly string[] UserDestinations = [.. OutputDestination.All.Where(d => d != OutputDestination.LocalTest)];
    private static readonly string[] UserAlsoDestinations = [.. DualOutput.AlsoSendToChoices.Where(d => d != OutputDestination.LocalTest)];

    public bool ShowDeveloperOptions => _host.DeveloperOptions;
    public IReadOnlyList<string> Destinations => ShowDeveloperOptions ? OutputDestination.All : UserDestinations;
    public IReadOnlyList<string> AlsoDestinations => ShowDeveloperOptions ? DualOutput.AlsoSendToChoices : UserAlsoDestinations;

    /// <summary>
    /// Moves a saved local test destination to a listed one. A custom address or a saved key keeps
    /// its server under Other platform, so a saved key never goes to a different server.
    /// </summary>
    private void HideDeveloperOptions(StreamPreferences loaded)
    {
        _settings.TlsVerify = true;
        if (_settings.Destination == OutputDestination.LocalTest)
        {
            var url = _settings.ServerUrl;
            if (url == OutputDestination.SuggestedServerUrl(OutputDestination.LocalTest) && !loaded.SaveKeyForReuse)
            {
                _settings.ChangeDestination(OutputDestination.Twitch);
            }
            else
            {
                _settings.ChangeDestination(OutputDestination.CustomRtmp);
                _settings.ServerUrl = url;
            }
        }

        if (_settings.AlsoSendTo == OutputDestination.LocalTest)
        {
            var url = _settings.AlsoServerUrl;
            _settings.ChangeAlsoSendTo(OutputDestination.CustomRtmp);
            _settings.AlsoServerUrl = url;
        }
    }
    public IReadOnlyList<string> Inputs { get; } = [ScreenInput, TestInput];
    public IReadOnlyList<string> Encoders { get; private set; } = EncoderLabels.AllSelectable;
    public ObservableCollection<QualityChoice> Qualities { get; } =
    [
        new(8000, "Highest (8 Mbps)"),
        new(6000, "High (6 Mbps)"),
        new(4500, "Medium (4.5 Mbps)"),
        new(2500, "Low (2.5 Mbps)"),
        new(1000, "Lowest (1 Mbps)")
    ];

    public IReadOnlyList<AudioEndpointChoice> Microphones { get; private set; } = [AudioEndpointChoices.DefaultMicrophone];
    public IReadOnlyList<AudioEndpointChoice> Loopbacks { get; private set; } = [AudioEndpointChoices.DefaultLoopback];

    // Output settings

    public string Destination
    {
        get => _settings.Destination;
        set
        {
            if (value is null || value == _settings.Destination) return;
            _settings.ChangeDestination(value);
            var notice = MoveKey(StreamKeySlot.Primary);
            Edited(nameof(Destination), nameof(ServerUrl), nameof(SaveCopy), nameof(IsStreaming),
                nameof(IsServerUrlVisible), nameof(HasServerUrlHint), nameof(KeyLabel), nameof(ProtocolNote), nameof(HasProtocolNote),
                nameof(GoLiveLabel), nameof(Summary), nameof(PreviewMessage));
            ShowNotice(notice);
        }
    }

    public string ServerUrl
    {
        get => _settings.ServerUrl;
        set { if (value != _settings.ServerUrl) { _settings.ServerUrl = value; MoveServer(StreamKeySlot.Primary, nameof(ServerUrl)); } }
    }

    public string StreamKey
    {
        get => _settings.StreamKey;
        set
        {
            if (value == _settings.StreamKey) return;
            _settings.StreamKey = value;
            KeyNote.Cancel();
            var notice = _preferences.KeyEdited(StreamKeySlot.Primary, _rememberKey, value);
            Edited();
            ShowNotice(notice);
        }
    }

    public bool RememberKey
    {
        get => _rememberKey;
        set => ChangeReuse(StreamKeySlot.Primary, value);
    }

    public bool SaveCopy
    {
        get => _settings.SaveCopy;
        set { if (value != _settings.SaveCopy) { _settings.SaveCopy = value; Edited(nameof(SaveCopy), nameof(Summary)); } }
    }

    public string RecordingPath
    {
        get => _settings.RecordingPath;
        set { if (value != _settings.RecordingPath) { _settings.RecordingPath = value; Edited(nameof(RecordingPath), nameof(Summary), nameof(AlsoNote)); } }
    }

    public QualityChoice? Quality
    {
        get => Qualities.FirstOrDefault(q => q.Kbps == _settings.BitrateKbps);
        set { if (value is not null && value.Kbps != _settings.BitrateKbps) SetBitrate(value.Kbps); }
    }

    public string BitrateText
    {
        get => _bitrateText;
        set
        {
            if (value == _bitrateText) return;
            _bitrateText = value;
            // An unreadable number fails validation instead of silently keeping the old one.
            _settings.BitrateKbps = int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var kbps) ? kbps : 0;
            if (StreamConfigValidator.ValidateBitrate(_settings.BitrateKbps) is null) EnsureQualityChoice();
            Edited(nameof(BitrateText), nameof(Quality));
        }
    }

    public string Encoder
    {
        get => _settings.Encoder;
        set { if (value is not null && value != _settings.Encoder) { _settings.Encoder = value; Edited(); } }
    }

    public string Input
    {
        get => UsesScreen ? ScreenInput : TestInput;
        set
        {
            if (value is null || value == Input) return;
            _settings.InputKind = value == TestInput ? CaptureInputKind.Synthetic : CaptureInputKind.WindowsCapture;
            PickScreen.RaiseCanExecuteChanged();
            Edited(nameof(Input), nameof(UsesScreen), nameof(PreviewMessage));
        }
    }

    public AudioEndpointChoice Microphone
    {
        get => Microphones.FirstOrDefault(m => m.Id == _settings.MicrophoneId) ?? Microphones[0];
        set { if (value is not null) ChooseMicrophone(value); }
    }

    public AudioEndpointChoice Loopback
    {
        get => Loopbacks.FirstOrDefault(m => m.Id == _settings.LoopbackId) ?? Loopbacks[0];
        set { if (value is not null) { _settings.LoopbackId = value.Id; Raise(); } }
    }

    public bool TlsVerify
    {
        get => _settings.TlsVerify;
        set { if (value != _settings.TlsVerify) { _settings.TlsVerify = value; Edited(); } }
    }


    public string AlsoSendTo
    {
        get => _settings.AlsoSendTo;
        set
        {
            if (value is null || value == _settings.AlsoSendTo) return;
            _settings.ChangeAlsoSendTo(value);
            var notice = MoveKey(StreamKeySlot.Also);
            IsVerticalPreview = HasAlso;
            // Going live with a second output turns the canvas on even when its preview is off.
            if (!HasAlso) _service.Vertical.Enabled = false;
            Edited(nameof(AlsoSendTo), nameof(AlsoServerUrl), nameof(HasAlso), nameof(NeedsAlsoDetails), nameof(AlsoNote),
                nameof(HasAlsoServerUrlHint), nameof(AlsoKeyLabel), nameof(Summary), nameof(GoLiveLabel));
            ShowNotice(notice);
            RefreshLanes();
        }
    }

    public string AlsoServerUrl
    {
        get => _settings.AlsoServerUrl;
        set { if (value != _settings.AlsoServerUrl) { _settings.AlsoServerUrl = value; MoveServer(StreamKeySlot.Also, nameof(AlsoServerUrl)); } }
    }

    public string AlsoStreamKey
    {
        get => _settings.AlsoStreamKey;
        set
        {
            if (value == _settings.AlsoStreamKey) return;
            _settings.AlsoStreamKey = value;
            AlsoKeyNote.Cancel();
            var notice = _preferences.KeyEdited(StreamKeySlot.Also, _rememberAlsoKey, value);
            Edited();
            ShowNotice(notice);
        }
    }

    public bool RememberAlsoKey
    {
        get => _rememberAlsoKey;
        set => ChangeReuse(StreamKeySlot.Also, value);
    }

    private bool IsRecordOnly => OutputDestination.IsRecordOnly(Destination);
    private bool RecordsOnly => VerticalRecording.RecordsOnly(Destination, AlsoSendTo);
    public bool IsStreaming => !IsRecordOnly;
    public bool IsServerUrlVisible => IsStreaming && (IsAdvancedOpen || OutputSettingsRules.NeedsServerUrl(Destination));
    public string KeyLabel => OutputSettingsRules.IsWhip(Destination) ? "WHIP token (optional)" : "Stream key";
    public string AlsoKeyLabel => OutputSettingsRules.IsWhip(AlsoSendTo) ? "Second WHIP token (optional)" : "Second stream key";
    public bool HasAlso => DualOutput.IsEnabled(AlsoSendTo);
    public bool UsesScreen => _settings.InputKind == CaptureInputKind.WindowsCapture;
    public string ServerUrlHint => OutputDestination.OtherPlatformHint;
    public bool HasServerUrlHint => OutputSettingsRules.ShowsServerUrlHint(Destination);
    public bool HasAlsoServerUrlHint => OutputSettingsRules.ShowsServerUrlHint(AlsoSendTo);
    public bool HasProtocolNote => OutputSettingsRules.ShowsProtocolNote(Destination);
    public string ProtocolNote => PlainMessages.ProtocolNote;
    public string AlsoNote => VerticalRecording.IsSelected(AlsoSendTo)
        ? $"Records the vertical version to a new file each time in {VerticalRecording.FolderFor(RecordingPath)}. The file is finished when you stop."
        : PlainMessages.AlsoNote;

    public string Summary
    {
        get
        {
            var parts = new List<string>();
            if (OutputSettingsRules.RecordsLocally(Destination, SaveCopy))
            {
                parts.Add(RecordingSummary());
            }

            if (HasAlso) parts.Add(NeedsAlsoDetails ? $"Also sending a vertical version to {AlsoSendTo}." : "Also recording a vertical version to this PC.");
            return string.Join("\n", parts);
        }
    }

    // Session state

    public bool IsEditing => _editing;
    public bool IsRunning => !_editing;
    public string GoLiveLabel => IsRunning
        ? (RecordsOnly ? "Stop recording" : "Stop streaming")
        : (RecordsOnly ? "Start recording" : "Go live");

    public string Badge => _badge;
    public bool HasBadge => _badge.Length > 0;
    public string LaneStatus => _laneStatus;
    public string SourceLabel => _sourceLabel;
    public bool IsHidden => _hidden;
    public bool IsStepDownVisible => _health.StepDownVisible;

    public string PreviewMessage =>
        _hidden ? "Everything is hidden"
        : !UsesScreen ? "The test pattern has no preview"
        : IsRunning ? "Waiting for video…"
        : _source is null ? "Choose a screen or window to see a preview"
        : _session.PreviewUnavailable ? "Preview stopped. Choose a screen or window again."
        : "Waiting for video…";

    /// <summary>Looks up sound devices and encoders. Call once the window is shown.</summary>
    internal async Task DiscoverDevicesAsync()
    {
        var (microphones, loopbacks) = await Task.Run(AudioEndpointChoices.List);
        if (_closed) return;
        ListMicrophones(microphones);
        Loopbacks = loopbacks;
        RaiseAll(nameof(Loopbacks), nameof(Loopback));

        var encoders = await OutputSettingsRules.DiscoverEncodersAsync(_service.FfmpegPath, _service.EncoderProbe);
        if (_closed || encoders is not { Count: > 0 } || IsRunning) return;
        var chosen = encoders[OutputSettingsRules.EncoderIndexAfterDiscovery(encoders, _settings.Encoder)];
        _settings.Encoder = chosen;
        Encoders = encoders;
        // Not a user edit, so launch warnings stay visible.
        RaiseAll(nameof(Encoders), nameof(Encoder));
        RefreshReadiness();
    }

    internal async Task PickScreenAsync()
    {
        if (_picking || IsRunning) return;
        _picking = true;
        PickScreen.RaiseCanExecuteChanged();
        try
        {
            var picked = _host.CaptureSupported()
                ? await _host.PickSource()
                : new PickedSource(new CaptureSourceSelection(CaptureSelectionOutcome.Unsupported, null, null, null), null);
            if (_closed) return;
            var result = CapturePickResult.Describe(picked.Selection, picked.Source is not null);
            if (result.Label is not null)
            {
                _source = result.Keep ? picked.Source : null;
                _sourceName = result.Keep ? picked.Selection.DisplayName : null;
                _sourceLabel = _source is null ? result.Label : _sourceName ?? "Your screen";
                RaiseAll(nameof(SourceLabel), nameof(PreviewMessage));
            }

            _notice = _source is not null || picked.Selection.Outcome == CaptureSelectionOutcome.Canceled ? null
                : result.Notice.StartsWith("WGC unsupported", StringComparison.Ordinal) ? "Screen capture is not available on this PC."
                : result.Notice;
            RefreshReadiness();
        }
        finally
        {
            _picking = false;
            PickScreen.RaiseCanExecuteChanged();
        }
    }

    internal async Task ToggleSessionAsync()
    {
        if (IsRunning)
        {
            await StopAsync();
            return;
        }

        Advanced.Commit();
        _notice = null;
        var generation = _session.Generation;
        var start = _session.StartAsync(BuildConfig(), _source,
            new StartSaveOptions(IsAdvancedOpen, _rememberKey, _rememberAlsoKey));
        if (_session.Generation != generation)
        {
            _settings.RememberSrtEncryption();
            _startedAt = Clock();
            SetHidden(false);
        }

        await start;
        // A start refused before it began keeps its error on screen.
        if (_closed || _session.Generation == generation) return;
        if (!_session.IsBusy && _editing) RefreshReadiness();
    }

    private async Task StopAsync()
    {
        _stopping = true;
        GoLive.RaiseCanExecuteChanged();
        try
        {
            await _session.StopAsync();
        }
        finally
        {
            _stopping = false;
            if (!_closed)
            {
                RefreshReadiness();
                GoLive.RaiseCanExecuteChanged();
            }
        }
    }

    private void Hide()
    {
        var wasBusy = _session.IsBusy;
        SetHidden(true);
        // The controller covers output and ends any starting or running session.
        _session.TurnPrivacyOff();
        if (!wasBusy)
        {
            _notice = "Everything is hidden.";
            UpdateStatus();
            return;
        }

        if (!_stopping && StreamSessionController.EndStreamOnPrivacyOff) _ = FinishHidingAsync(_session.StopInFlight);
    }

    private async Task FinishHidingAsync(Task stop)
    {
        _stopping = true;
        GoLive.RaiseCanExecuteChanged();
        try { await stop; }
        finally
        {
            _stopping = false;
            if (!_closed)
            {
                RefreshReadiness();
                GoLive.RaiseCanExecuteChanged();
            }
        }
    }

    internal void ApplyHealth(StreamHealthWarning? warning)
    {
        if (!IsRunning) return;
        SetHealth(_session.DescribeHealth(warning));
    }

    private void ApplyStepDown()
    {
        var result = _session.ApplyStepDown(_settings.BitrateKbps);
        SetBitrate(result.BitrateKbps);
        SetHealth(result.Health with { Text = result.FooterText });
    }

    private void SetHealth(HealthView health)
    {
        _health = health;
        Raise(nameof(IsStepDownVisible));
        LowerQuality.RaiseCanExecuteChanged();
        UpdateStatus();
    }

    private void SetHidden(bool hidden)
    {
        _hidden = hidden;
        RaiseAll(nameof(IsHidden), nameof(PreviewMessage));
        HideEverything.RaiseCanExecuteChanged();
        AdvancedSessionChanged();
    }

    internal Task ShutdownAsync()
    {
        if (_shutdown is not null) return _shutdown;
        CloseAdvanced();
        _closed = true;
        _service.PreviewEnded -= OnPreviewEnded;
        _events.Dispose();
        CloseSourcesAndSound();
        return _shutdown = SessionEvents.ShutdownAsync(_service, _session.StopInFlight);
    }

    private void SaveSettings()
    {
        Advanced.Commit();
        var problem = SafeMode.IsActive ? SafeMode.ReadOnlyNotice
            : IsRunning
            ? PreferencesSession.TrySaveAdvancedVisible(IsAdvancedOpen)
            : StreamConfigValidator.ValidateBitrate(_settings.BitrateKbps) is { } invalid
                ? $"Settings were not saved. {invalid}"
                : SaveOutputSettings();

        var showingSaveNotice = _saveNotice is not null && _notice == _saveNotice;
        if (problem is null)
        {
            // A later successful save clears only its own warning.
            if (showingSaveNotice)
            {
                _notice = _noticeBeforeSave;
                UpdateStatus();
            }

            _saveNotice = _noticeBeforeSave = null;
            return;
        }

        if (!showingSaveNotice) _noticeBeforeSave = _notice;
        _saveNotice = problem;
        ShowNotice(problem);
    }

    private StreamConfig BuildConfig() => WithAdvanced(_settings.BuildConfig(_source, _sourceName));

    private void ChangeReuse(StreamKeySlot slot, bool value)
    {
        var also = slot == StreamKeySlot.Also;
        if (value == (also ? _rememberAlsoKey : _rememberKey)) return;
        if (!value && AskBeforeDeletingKey(slot)) return;
        var ok = _preferences.TryChangeReuse(slot, also ? _rememberKey : value, also ? value : _rememberAlsoKey,
            also ? AlsoStreamKey : StreamKey, out var notice);
        if (ok)
        {
            if (also) _rememberAlsoKey = value; else _rememberKey = value;
        }

        var name = also ? nameof(RememberAlsoKey) : nameof(RememberKey);
        // A refused change must reach the checkbox after its own update finishes.
        if (ok) Raise(name); else _host.Post(() => Raise(name));
        _notice = notice;
        RefreshReadiness();
    }

    private void SetBitrate(int kbps)
    {
        _settings.BitrateKbps = kbps;
        _bitrateText = kbps.ToString(CultureInfo.InvariantCulture);
        EnsureQualityChoice();
        Edited(nameof(BitrateText), nameof(Quality));
    }

    private void EnsureQualityChoice()
    {
        var kbps = _settings.BitrateKbps;
        if (Qualities.Any(q => q.Kbps == kbps)) return;
        // Keep one custom entry, so partly typed numbers do not pile up.
        var custom = new QualityChoice(kbps, $"Custom ({kbps} kbps)");
        if (Qualities.Count > PresetQualities) Qualities[PresetQualities] = custom;
        else Qualities.Add(custom);
    }

    private void Edited([CallerMemberName] string? name = null) => Edited([name!]);

    private void Edited(string first, string second, params string[] rest) => Edited([first, second, .. rest]);

    private void Edited(string[] names)
    {
        RaiseAll(names);
        if (_editing) _notice = null;
        RefreshReadiness();
    }

    private void RaiseAll(params string[] names)
    {
        foreach (var name in names) Raise(name);
    }

    private void ShowNotice(string? notice)
    {
        if (notice is null) return;
        _notice = notice;
        UpdateStatus();
    }

    private void RefreshReadiness()
    {
        if (_closed || _session.IsBusy || _stopping) return;
        var readiness = _session.CheckReadiness(BuildConfig(), _source);
        _ = ShowPreviewStateAsync();
        _canStart = readiness.CanStart;
        _statusCore = readiness.StatusText;
        GoLive.RaiseCanExecuteChanged();
        UpdateStatus();
    }

    private void OnPreviewEnded() => _host.Post(() =>
    {
        if (_closed) return;
        _session.NotePreviewEnded();
        Raise(nameof(PreviewMessage));
    });

    private async Task ShowPreviewStateAsync()
    {
        await _session.PreviewSettled;
        if (!_closed) Raise(nameof(PreviewMessage));
    }

    private void RefreshLanes()
    {
        var lanes = _session.DescribeLanes(AlsoSendTo);
        _primaryLaneStatus = DiagnosticRedactor.Redact(PlainMessages.Lane(lanes.PrimaryText), StreamKey, AlsoStreamKey);
        _laneStatus = DiagnosticRedactor.Redact(PlainMessages.Lane(lanes.AlsoText), StreamKey, AlsoStreamKey);
        RaiseAll(nameof(PrimaryLaneStatus), nameof(LaneStatus));
        if (IsRunning || _service.Lanes.Also?.RecordingNote is not null) UpdateStatus();
    }

    private void ApplyStatus(SessionStatusView view)
    {
        if (_closed) return;
        // A Stopped event queued by an earlier session must not unlock a newer start.
        if (view.Status == StreamStatus.Stopped && _session.StartRequested && _session.IsActive) return;

        _statusCore = view.StatusText;
        _badge = view.Status switch
        {
            StreamStatus.Running => RecordsOnly ? "REC" : "LIVE",
            StreamStatus.Starting or StreamStatus.Reconnecting => view.BadgeText,
            _ => string.Empty
        };
        RaiseAll(nameof(Badge), nameof(HasBadge));
        SetEditing(view.EditingEnabled);
        _canStop = view.StopEnabled;
        if (view.Health is not null) SetHealth(view.Health);
        if (view.Activity is not null) _notice = view.Activity;
        if (view.Status is StreamStatus.Running or StreamStatus.Reconnecting) NoteLateFallback();
        RefreshLanes();
        GoLive.RaiseCanExecuteChanged();
        UpdateStatus();
        if (view.EditingEnabled) RefreshReadiness();
    }

    private void SetEditing(bool enabled)
    {
        _editing = enabled;
        if (!enabled) _canStart = false;
        RaiseAll(nameof(IsEditing), nameof(IsRunning), nameof(GoLiveLabel), nameof(PreviewMessage));
        GoLive.RaiseCanExecuteChanged();
        PickScreen.RaiseCanExecuteChanged();
        AdvancedSessionChanged();
    }

    private void UpdateStatus()
    {
        var text = Plain(_statusCore);
        if (_health.Text.Length > 0) text = PlainMessages.Health(_health.Text);
        else text = WithLanes(text);
        if (_notice is not null) text = WithNotice(PlainMessages.Notice(_notice), text);
        Status = DiagnosticRedactor.Redact(text, StreamKey, AlsoStreamKey);
        RefreshRecordingSummary();
        NoteErrorDetail();
        RefreshSrtEncryption();
        RefreshNotes();
        if (_hidden) RefreshSafety();
    }

    private string Plain(string text)
    {
        var live = IsRecordOnly ? AlsoSendTo : Destination;
        var where = live is OutputDestination.Twitch or OutputDestination.YouTube ? live : "your server";
        if (text == "Ready")
        {
            return RecordsOnly ? "Ready to record to this PC." : $"Ready to go live on {where}.";
        }

        if (text.StartsWith("Running", StringComparison.Ordinal))
        {
            if (_hidden) return "Everything is hidden.";
            return RecordsOnly ? "Recording to this PC." : $"You are live on {where}.";
        }

        if (_service.Status == StreamStatus.Failed && !text.StartsWith("Failed", StringComparison.Ordinal)
            && _canStart && _editing)
        {
            return "Could not continue: " + PlainMessages.Describe(text);
        }

        return text switch
        {
            StreamSessionController.PickSourceMessage => "Choose a screen or window to share.",
            "RTMP / RTMPS URL is required." => "Enter your server address to go live.",
            "Also send to: RTMP / RTMPS URL is required." => "Enter the second server address in Settings under Advanced.",
            "Stream Key is required." => "Enter your stream key to go live.",
            "Also send to: Stream Key is required." => "Enter the second stream key in Settings under Advanced.",
            "Failed" => "Something went wrong. Try again.",
            _ when text.StartsWith("Failed: ", StringComparison.Ordinal) => "Could not continue: " + PlainMessages.Describe(text[8..]),
            "Stopped" => RecordsOnly ? "Recording ended." : "Stream ended.",
            // Match the text only: probing capture support on every status update can stall the UI.
            _ when text.StartsWith("WGC unsupported", StringComparison.Ordinal) => "Screen capture is not available on this PC.",
            _ => PlainMessages.Describe(text)
        };
    }

    string IStreamSessionView.ActivityText
    {
        get => _activity;
        set
        {
            _activity = value;
            // Launch details stay out of the status line; key and save problems do not.
            var cut = value.IndexOf("Launch args:", StringComparison.Ordinal);
            if (cut >= 0) NoteEncoder();
            var notice = TakeSoundNotice((cut >= 0 ? value[..cut] : value).Trim());
            if (notice.Length > 0 && !notice.StartsWith("Launch requested", StringComparison.Ordinal) && notice != "Start failed.")
            {
                ShowNotice(cut >= 0 ? Join(_notice, notice) : notice);
            }
        }
    }

    string IStreamSessionView.CurrentStreamKey => StreamKey;
    string IStreamSessionView.CurrentAlsoStreamKey => AlsoStreamKey;
    void IStreamSessionView.ShowStatusText(string text) { _statusCore = text; UpdateStatus(); }
    void IStreamSessionView.SetStartEnabled(bool enabled) { _canStart = enabled; GoLive.RaiseCanExecuteChanged(); }
    void IStreamSessionView.SetStopEnabled(bool enabled) { _canStop = enabled; GoLive.RaiseCanExecuteChanged(); }
    void IStreamSessionView.SetEditingEnabled(bool enabled) => SetEditing(enabled);
    void IStreamSessionView.ShowStatus(SessionStatusView view) => ApplyStatus(view);
    void IStreamSessionView.RefreshReadiness() => RefreshReadiness();
}
