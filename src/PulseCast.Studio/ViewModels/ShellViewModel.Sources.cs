using PulseCast.App.Services;
using PulseCast.Studio.Mvvm;

namespace PulseCast.Studio.ViewModels;

public sealed partial class ShellViewModel
{
    private SavedLayouts? _savedLayouts;
    // Saving runs off the UI thread, so it reads this copy of the typed keys and addresses.
    private volatile string[] _secrets = [];
    private bool _firstRun;

    public SourcesViewModel SourcePanel { get; private set; } = null!;
    public MixerViewModel Sound { get; private set; } = null!;
    public SetupGuideViewModel Guide { get; private set; } = null!;

    /// <summary>Shared with later slices, such as studio mode and shortcuts.</summary>
    internal CameraLayoutController CameraLayout => SourcePanel.Controller;

    internal bool IsPicking => _picking;

    private void ConnectSourcesAndSound(LoadedPreferences loaded)
    {
        var controller = new CameraLayoutController(_service);
        _secrets = CurrentSecrets();
        if (_host.SaveLayouts)
        {
            _savedLayouts = new SavedLayouts(_service, controller, secrets: () => _secrets);
            _savedLayouts.NoticeReady += notice => _host.Post(() => { if (!_closed) AddNotice(notice); });
            if (_savedLayouts.Load() is { } notice) _notice = Join(_notice, notice);
        }

        SourcePanel = new SourcesViewModel(_service, controller, _host.Post);
        Sound = new MixerViewModel(_service.Mixer, () => _service.PhoneCamera.IsRunning);
        ConnectSound(loaded.Preferences);
        Guide = new SetupGuideViewModel(this, FinishGuide);
        OpenSetupGuide = new RelayCommand(ShowGuide, () => _editing);
        _firstRun = !loaded.Preferences.FirstRunCompleted;

        PropertyChanged += (_, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(StreamKey) or nameof(AlsoStreamKey) or nameof(ServerUrl) or nameof(AlsoServerUrl):
                    _secrets = CurrentSecrets();
                    _savedLayouts?.SecretsChanged();
                    break;
                case nameof(IsHidden):
                    SourcePanel.IsCovered = _hidden;
                    Sound.Refresh();
                    break;
                case nameof(IsLightTheme):
                    _host.Post(SourcePanel.Refresh);
                    break;
                case nameof(IsEditing):
                    OpenSetupGuide.RaiseCanExecuteChanged();
                    break;
            }
        };

        if (_host.OpenGuideOnFirstRun && _firstRun) ShowGuide();
    }

    private string[] CurrentSecrets() => [StreamKey, AlsoStreamKey, ServerUrl, AlsoServerUrl, .. _preferences.SetAsideKeys];

    private void ShowGuide()
    {
        Guide.Open(_firstRun);
        Raise(nameof(IsShellEnabled));
    }

    private void FinishGuide(bool finish)
    {
        var before = _notice;
        if (finish && _editing)
        {
            // Applying choices is not a reason to drop a launch warning.

            Input = ScreenInput;
            var keyBefore = StreamKey;
            Destination = Guide.Destination;
            if (keyBefore.Length > 0 && StreamKey.Length == 0 && _notice is not null) before = Join(before, _notice);
            Microphone = Guide.Microphone;
            // Setup chooses the starting layout, even when studio mode is on.
            if (Guide.Layout is { } layout)
            {
                CameraLayout.ChooseLayout(layout, studioModeOn: false);
                SourcePanel.Refresh();
            }
        }

        // These saves leave reuse flags and saved keys alone, and never replace an unreadable file.
        var problem = PreferencesSession.CompleteFirstRun();
        if (finish && _editing && problem is null)
        {
            problem = PulseCast.App.Validation.StreamConfigValidator.ValidateBitrate(_settings.BitrateKbps) is { } invalid
                ? $"Settings were not saved. {invalid}"
                : SaveOutputSettings();
        }

        _firstRun = false;
        _notice = problem is null ? before : Join(before, problem);
        Raise(nameof(IsShellEnabled));
        UpdateStatus();
    }

    private void AddNotice(string notice)
    {
        _notice = Join(_notice, notice);
        UpdateStatus();
    }

    private static string Join(string? first, string second) =>
        string.IsNullOrEmpty(first) ? second : first.Contains(second, StringComparison.Ordinal) ? first : $"{first} {second}";

    private void CloseSourcesAndSound()
    {
        SaveSound();
        _savedLayouts?.Dispose();
        SourcePanel.Dispose();
    }
}
