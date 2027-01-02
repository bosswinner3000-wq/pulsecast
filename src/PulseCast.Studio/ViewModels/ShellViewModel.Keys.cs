using PulseCast.App.Services;

namespace PulseCast.Studio.ViewModels;

public sealed partial class ShellViewModel
{
    private StreamKeyTarget KeyTarget(StreamKeySlot slot) => slot == StreamKeySlot.Also
        ? StreamKeyTarget.Of(_settings.AlsoSendTo, _settings.AlsoServerUrl)
        : StreamKeyTarget.Of(_settings.Destination, _settings.ServerUrl);

    private void BindKeysToServers(LoadedPreferences loaded)
    {
        _settings.DeveloperDefaults = _host.DeveloperOptions;
        // Loading fills in the sample address, which only developer options use.
        if (!_host.DeveloperOptions && loaded.AlsoServerUrlWasBlank && OutputSettingsRules.ShowsProtocolNote(_settings.AlsoSendTo))
        {
            _settings.AlsoServerUrl = string.Empty;
        }

        _preferences.SrtEncryptionFor = _settings.SrtEncryptionToSave;
        _preferences.BindKeysToServers(KeyTarget(StreamKeySlot.Primary), KeyTarget(StreamKeySlot.Also));
    }

    // Writes the field directly: the property setters would treat an empty key as a request to delete it.
    private string? MoveKey(StreamKeySlot slot)
    {
        var also = slot == StreamKeySlot.Also;
        NoteFor(slot).Cancel();
        var current = also ? _settings.AlsoStreamKey : _settings.StreamKey;
        var key = _preferences.MoveKey(slot, KeyTarget(slot), current, also ? _rememberAlsoKey : _rememberKey, out var notice);
        if (key == current) return notice;
        if (also) _settings.AlsoStreamKey = key; else _settings.StreamKey = key;
        Raise(also ? nameof(AlsoStreamKey) : nameof(StreamKey));
        return notice;
    }

    /// <summary>Call when the user leaves an address field.</summary>
    internal void SettleServer(StreamKeySlot slot) => ShowNotice(_preferences.SettleKey(slot));

    private void MoveServer(StreamKeySlot slot, string name)
    {
        var notice = MoveKey(slot);
        Edited(name);
        ShowNotice(notice);
    }
}
