using PulseCast.App.Models;
using PulseCast.App.Services;

namespace PulseCast.Studio.ViewModels;

/// <summary>Keeps sound choices between launches and reports missing microphones.</summary>
public sealed partial class ShellViewModel
{
    internal const string SavedMicrophoneMissing =
        "Your saved microphone isn't connected, so PulseCast will use the default microphone.";

    private static readonly string[] MissingAudioNotices =
    [
        "No microphone or sound output found, so PulseCast started without them.",
        "No microphone found, so PulseCast started without one.",
        "No sound output found, so PulseCast started without computer sound."
    ];

    private bool _listingMicrophones;
    private bool _soundLive;

    private void ConnectSound(StreamPreferences loaded)
    {
        if (loaded.Sound?.MicrophoneId is { } id)
        {
            // Listed until discovery finishes, so nothing mistakes it for the default.
            _settings.MicrophoneId = id;
            Microphones = [AudioEndpointChoices.DefaultMicrophone, new(id, "Saved microphone")];
        }

        Sound.Attach(this, _service.Mixer, loaded.Sound);
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(IsEditing)) SoundSessionChanged();
        };
    }

    private void ChooseMicrophone(AudioEndpointChoice value)
    {
        if (_listingMicrophones) return;
        var changed = value.Id != _settings.MicrophoneId;
        _settings.MicrophoneId = value.Id;
        Raise(nameof(Microphone));
        if (changed && _editing && Sound.HasNotice) Sound.ShowNotice(null);
    }

    internal void ListMicrophones(IReadOnlyList<AudioEndpointChoice> found)
    {
        var id = _settings.MicrophoneId;
        var match = found.FirstOrDefault(m => string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase));
        if (match is null && id is not null)
        {
            // The choice stays saved for when the device returns. Capture falls back the same way.
            found = [.. found, new(id, "Saved microphone (not connected)")];
            Sound.ShowNotice(SavedMicrophoneMissing);
        }
        else if (match is not null)
        {
            _settings.MicrophoneId = match.Id;
        }

        _listingMicrophones = true;
        try
        {
            Microphones = found;
            RaiseAll(nameof(Microphones), nameof(Microphone));
        }
        finally { _listingMicrophones = false; }
    }

    private StreamConfig WithSound(StreamConfig config)
    {
        config.Sound = Sound.Capture(_settings.MicrophoneId);
        return config;
    }

    private void SaveSound() => PreferencesSession.TrySaveSound(Sound.Capture(_settings.MicrophoneId));

    private void SoundSessionChanged()
    {
        if (_soundLive == IsRunning) return;
        _soundLive = IsRunning;
        Sound.SetLive(_soundLive);
        if (!_soundLive)
        {
            Sound.ShowNotice(null);
            // Changes made during the session, including remote mutes.
            SaveSound();
            return;
        }

        if (Sound.HasNotice) Sound.ShowNotice("Your saved microphone isn't connected, so PulseCast is using the default microphone.");
    }

    /// <summary>Moves a missing-device notice into the Sound panel, where later messages can't replace it.</summary>
    private string TakeSoundNotice(string notice)
    {
        if (!IsRunning) return notice;
        var found = MissingAudioNotices.FirstOrDefault(n => notice.Contains(n, StringComparison.Ordinal));
        if (found is null) return notice;
        Sound.ShowNotice(found);
        return notice.Replace(found, string.Empty, StringComparison.Ordinal).Trim();
    }
}
