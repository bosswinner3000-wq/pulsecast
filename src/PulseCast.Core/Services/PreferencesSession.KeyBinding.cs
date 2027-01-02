using PulseCast.App.Models;

namespace PulseCast.App.Services;

/// <summary>Keeps each stream key with the server it was entered for.</summary>
internal sealed partial class PreferencesSession
{
    private static readonly StreamKeySlot[] Slots = [StreamKeySlot.Primary, StreamKeySlot.Also];
    private bool _bindKeys;

    /// <summary>
    /// Call before <see cref="RestoreKeys"/> with the destinations the host shows. From then on
    /// keys stay with their server, and saving a key also saves its destination.
    /// </summary>
    public void BindKeysToServers(StreamKeyTarget primary, StreamKeyTarget also)
    {
        _bindKeys = true;
        _primary.Shelf = new StreamKeyShelf();
        _also.Shelf = new StreamKeyShelf();
        _primary.Shown = primary;
        _also.Shown = also;
    }

    /// <summary>
    /// With unreadable settings, a bound key brings its own destination back in memory.
    /// Call before the host builds its fields. Nothing is written.
    /// </summary>
    public static LoadedPreferences UseBoundTargets(LoadedPreferences loaded)
    {
        if (!loaded.Unreadable) return loaded;
        foreach (var slot in Slots)
        {
            if (StreamKeyBinding.Read(slot) is not { Sends: true } bound) continue;
            bound.ApplyTo(slot, loaded.Preferences);
            if (slot == StreamKeySlot.Also) loaded = loaded with { AlsoServerUrlWasBlank = false };
        }

        return loaded;
    }

    /// <summary>Keys set aside for other servers, so they stay out of saved text.</summary>
    public IEnumerable<string> SetAsideKeys =>
        Slots.SelectMany(slot => State(slot).Shelf?.AsideKeys ?? []);

    private string? PlaceRestored(StreamKeySlot slot, LoadedPreferences loaded, string? key, ref string? notice)
    {
        var state = State(slot);
        var shelf = state.Shelf!;
        if (string.IsNullOrEmpty(key))
        {
            shelf.Restore(state.Shown, state.Shown, string.Empty);
            return key;
        }

        var bound = StreamKeyBinding.Read(slot);
        var owner = bound ?? state.Shown;
        state.Saved = owner;
        state.Legacy = bound is null && !loaded.Unreadable;
        var shown = shelf.Restore(state.Shown, owner, key);
        if (shown.Length == 0) notice = SetAsideNotice(slot, owner);
        return shown;
    }

    /// <summary>
    /// Call after the user changes a destination or address. Returns the key to show, which the
    /// host applies without calling <see cref="KeyEdited"/>. Saved ciphertext is never deleted here.
    /// </summary>
    public string MoveKey(StreamKeySlot slot, StreamKeyTarget next, string key, bool remember, out string? notice)
    {
        notice = null;
        var state = State(slot);
        var shelf = state.Shelf!;
        var before = shelf.Owner;
        var following = shelf.AwaitingServer;
        state.Shown = next;
        var shown = shelf.Move(next, key);

        if (following && shown.Length > 0 && shown == key && remember && !SafeMode.IsActive
            && state.Saved is { } saved && saved == before && shelf.Owner != before)
        {
            // The key was typed before its address, so its saved server follows along.
            if (StreamKeyBinding.CurrentHash(slot) is { } hash && StreamKeyBinding.TryWrite(slot, hash, shelf.Owner))
            {
                state.Saved = shelf.Owner;
                state.Legacy = false;
                notice = SaveTarget(slot);
            }
        }

        if (shown.Length == 0 && key.Length > 0 && next.Sends)
        {
            notice = state.HeldElsewhere && state.Saved is { } held
                ? SetAsideNotice(slot, held)
                : $"The {PlainName(slot)} was cleared because the server changed.";
        }

        return shown;
    }

    private string? PersistEdited(StreamKeySlot slot, bool enabled, string? key)
    {
        State(slot).Shelf!.Edited(key ?? string.Empty);
        var notice = Persist(slot, enabled, key);
        return notice is null && enabled && !string.IsNullOrEmpty(key) ? SaveTarget(slot) : notice;
    }

    private string? SaveTarget(StreamKeySlot slot)
    {
        try
        {
            // An unreadable file stays as it is; the binding alone remembers the server.
            if (!ConfigurationService.TryLoad(out var prefs)) return null;
            var target = State(slot).Shown;
            if (StreamKeyTarget.Of(slot, prefs) == target) return null;
            target.ApplyTo(slot, prefs);
            ConfigurationService.Save(prefs);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return SettingsSaveFailedNotice;
        }
    }

    /// <summary>Saves settings like <see cref="TrySaveSettings"/>, after pinning older keys to their server.</summary>
    public string? SaveSettings(StreamConfig config, bool advancedVisible)
    {
        if (_bindKeys)
        {
            if (ConfigurationService.TryLoad(out _) && !BindLegacyKeys()) return SettingsSaveFailedNotice;
            foreach (var slot in Slots) State(slot).Shelf!.Settle();
        }

        return TrySaveSettings(config, advancedVisible);
    }

    private bool PrepareStart(StreamConfig config)
    {
        if (!BindLegacyKeys()) return false;
        foreach (var slot in Slots)
        {
            var state = State(slot);
            state.Shown = StreamKeyTarget.Of(slot, config);
            state.Shelf!.Settle();
        }

        return true;
    }

    // Keys from earlier versions belong wherever settings pointed at launch. Record that before
    // settings can point elsewhere. Launch itself writes nothing.
    private bool BindLegacyKeys()
    {
        if (SafeMode.IsActive) return true;
        foreach (var slot in Slots)
        {
            var state = State(slot);
            if (!state.Legacy || state.Saved is not { } owner) continue;
            if (StreamKeyBinding.CurrentHash(slot) is not { } hash) continue;
            if (!StreamKeyBinding.TryWrite(slot, hash, owner)) return false;
            state.Legacy = false;
        }

        return true;
    }

    private static string PlainName(StreamKeySlot slot) => slot == StreamKeySlot.Also ? "second stream key" : "stream key";

    private static string SetAsideNotice(StreamKeySlot slot, StreamKeyTarget owner)
    {
        var where = owner.Destination is OutputDestination.Twitch or OutputDestination.YouTube
            ? owner.Destination
            : "another server";
        return $"Your saved {PlainName(slot)} is for {where}. It comes back when you choose that again, and a new key you enter here replaces it.";
    }
}
