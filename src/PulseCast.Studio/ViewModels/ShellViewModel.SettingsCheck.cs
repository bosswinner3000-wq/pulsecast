using PulseCast.App.Models;
using PulseCast.App.Services;
using PulseCast.App.Validation;
using PulseCast.Studio.Mvvm;

namespace PulseCast.Studio.ViewModels;

/// <summary>Explains problems inside Settings, where the status line is covered.</summary>
public sealed partial class ShellViewModel
{
    private const string AlsoPrefix = "Also send to: ";
    private int _lastGoodBitrate;
    private bool _settingsHeld;
    private RelayCommand? _undoBitrate;
    private string _alsoProblem = string.Empty;

    public string BitrateError => StreamConfigValidator.ValidateBitrate(_settings.BitrateKbps) ?? string.Empty;
    public bool HasBitrateError => BitrateError.Length > 0;

    public string RecordingError => StreamConfigValidator.ValidateRecording(_settings.BuildConfig()) switch
    {
        null => string.Empty,
        "Local recording path is required when Save a copy is on." => "Enter a recording file that ends in .mp4.",
        var error => PlainMessages.Describe(error)
    };
    public bool HasRecordingError => RecordingError.Length > 0;

    public string AlsoError => _alsoProblem;
    public bool HasAlsoError => _alsoProblem.Length > 0;
    public bool HasAlsoPassphraseError => HasAlsoError && _alsoProblem.StartsWith("The passphrase ", StringComparison.Ordinal);
    public bool HasAlsoFieldError => HasAlsoError && !HasAlsoPassphraseError;

    public string SettingsLockedNote => RecordsOnly
        ? "Stop recording to change these settings."
        : "Stop streaming to change these settings.";

    public bool IsSettingsHeld => _settingsHeld;
    public string SettingsHeldNote => $"Settings can't be saved yet. {BitrateError}";

    /// <summary>Puts back the last valid bitrate and closes Settings.</summary>
    public RelayCommand UndoBitrate => _undoBitrate ??= new RelayCommand(() =>
    {
        if (HasBitrateError) SetBitrate(_lastGoodBitrate);
        CloseSettingsNow();
    });

    private void CloseSettingsNow()
    {
        if (!IsSettingsOpen) return;
        // Only an invalid bitrate stops the save, so only that keeps Settings open.
        if (!IsRunning && HasBitrateError)
        {
            IsAdvancedOpen = true;
            _settingsHeld = true;
            RaiseAll(nameof(IsSettingsHeld), nameof(SettingsHeldNote));
            SaveSettings();
            return;
        }

        _settingsHeld = false;
        Raise(nameof(IsSettingsHeld));
        IsSettingsOpen = false;
        SaveSettings();
    }

    private static string WithNotice(string notice, string text) =>
        text.Length > 0 && notice.EndsWith(text, StringComparison.Ordinal) ? notice : $"{notice} {text}";

    private void RefreshNotes()
    {
        if (!HasBitrateError)
        {
            _lastGoodBitrate = _settings.BitrateKbps;
            if (_settingsHeld)
            {
                _settingsHeld = false;
                Raise(nameof(IsSettingsHeld));
            }
        }

        _alsoProblem = AlsoProblem();
        RaiseAll(nameof(BitrateError), nameof(HasBitrateError), nameof(RecordingError), nameof(HasRecordingError),
            nameof(AlsoError), nameof(HasAlsoError), nameof(HasAlsoPassphraseError), nameof(HasAlsoFieldError), nameof(SettingsLockedNote), nameof(SettingsHeldNote));
        RefreshKeyNotes();
    }

    // Empty fields and a missing passphrase already have their own prompts.
    private string AlsoProblem()
    {
        var config = _settings.BuildConfig();
        if (!NeedsAlsoDetails || config.AlsoServerUrl.Length == 0) return string.Empty;
        var error = StreamConfigValidator.ValidateUrl(config.AlsoServerUrl, OutputDestination.ResolveProtocol(config.AlsoSendTo));
        if (error is null && config.AlsoStreamKey.Length > 0)
        {
            error = StreamConfigValidator.ValidateAlsoSendTo(config);
            if (error is null || error.EndsWith(SrtEncryption.RequiredMessage, StringComparison.Ordinal)
                || error.EndsWith(SrtEncryption.SharedMessage, StringComparison.Ordinal)) return string.Empty;
            if (error.StartsWith(AlsoPrefix, StringComparison.Ordinal)) error = error[AlsoPrefix.Length..];
        }

        return error is null ? string.Empty : DiagnosticRedactor.Redact(PlainMessages.Describe(error), StreamKey, AlsoStreamKey);
    }
}
