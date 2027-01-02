using PulseCast.App.Models;

namespace PulseCast.App.Services;

/// <summary>Keeps each stream key with the server it was entered for.</summary>
internal sealed partial class PreferencesSession
{
    internal const string DestinationHeldNotice =
        "Your saved stream key can't be checked right now, so this destination wasn't saved. To save it anyway, turn off remembering the key.";
    internal const string BindingRetryNotice = "Could not save which server this key belongs to. PulseCast will try again.";

    private static readonly StreamKeySlot[] Slots = [StreamKeySlot.Primary, StreamKeySlot.Also];
    private readonly List<StreamKeySlot> _heldAtStart = [];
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
            if (slot == StreamKeySlot.Also && SafeMode.IsActive) continue;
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
        shelf.Restore(state.Shown, state.Shown, string.Empty);
        if (string.IsNullOrEmpty(key) && !state.RestoreUnresolved) return key;

        var known = StreamKeyBinding.TryRead(slot, out var bound);
        if (string.IsNullOrEmpty(key))
        {
            // The key could not be read yet. Remember where it belonged before settings move on.
            state.Saved = bound ?? state.Shown;
            // With ownership unknown, HeldTarget checks again before settings move on.
            state.Legacy = bound is null && !loaded.Unreadable;
            state.OwnerUnknown = !known;
            return key;
        }

        if (!known)
        {
            state.OwnerUnknown = true;
            notice = $"Could not tell which server your saved {PlainName(slot)} is for, so it was left out. Enter the key again to use it here.";
            return string.Empty;
        }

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
        var state = State(slot);
        var shelf = state.Shelf!;
        var before = shelf.Owner;
        var following = shelf.AwaitingServer;
        state.Shown = next;
        var shown = shelf.Move(next, key);

        if (following && shown.Length > 0 && shown == key && remember && !SafeMode.IsActive
            && shelf.Owner != before && (state.Pending ?? state.Saved) == before)
        {
            // The key was typed before its address, so its saved server follows along.
            state.Pending = shelf.Owner;
        }

        notice = RetryPending(slot);
        if (notice is null && shown.Length == 0 && key.Length > 0 && next.Sends)
        {
            notice = state.HeldElsewhere && state.Saved is { } held
                ? SetAsideNotice(slot, held)
                : $"The {PlainName(slot)} was cleared because the server changed.";
        }

        return shown;
    }

    /// <summary>Call when the user finishes editing an address. Later edits to another server set the key aside.</summary>
    public string? SettleKey(StreamKeySlot slot)
    {
        State(slot).Shelf?.Settle();
        return RetryPending(slot);
    }

    private string? RetryPending(StreamKeySlot slot) =>
        State(slot).Pending is not { } pending ? null
        : SyncPending(slot) ? SaveTarget(slot, pending)
        : BindingRetryNotice;

    private bool SyncPending(StreamKeySlot slot)
    {
        var state = State(slot);
        if (state.Pending is not { } pending) return true;
        if (!StreamKeyBinding.TryHash(slot, out var hash)) return false;
        if (hash is not null)
        {
            if (!StreamKeyBinding.TryWrite(slot, hash, pending)) return false;
            state.Saved = pending;
            state.Legacy = false;
        }

        state.Pending = null;
        return true;
    }

    private string? PersistEdited(StreamKeySlot slot, bool enabled, string? key)
    {
        State(slot).Shelf!.Edited(key ?? string.Empty);
        var notice = Persist(slot, enabled, key);
        return notice is null && enabled && !string.IsNullOrEmpty(key) ? SaveTarget(slot, State(slot).Shown) : notice;
    }

    private string? SaveTarget(StreamKeySlot slot, StreamKeyTarget target, bool? required = null)
    {
        try
        {
            // An unreadable file stays as it is; the binding alone remembers the server.
            if (!ConfigurationService.TryLoad(out var prefs)) return null;
            if (StreamKeyTarget.Of(slot, prefs) == target) return null;
            WriteTarget(slot, target, prefs, required ?? RequiresSrt(target, prefs));
            ConfigurationService.Save(prefs);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return SettingsSaveFailedNotice;
        }
    }

    /// <summary>
    /// Saves settings like <see cref="TrySaveSettings"/>, after pinning older keys to their server.
    /// May put a held destination back into <paramref name="config"/>.
    /// </summary>
    public string? SaveSettings(StreamConfig config, bool advancedVisible)
    {
        if (!_bindKeys || SafeMode.IsActive) return TrySaveSettings(config, advancedVisible);
        string? notice = null;
        foreach (var slot in Slots)
        {
            if (!SyncPending(slot)) notice ??= BindingRetryNotice;
            if (HeldTarget(slot, StreamKeyTarget.Of(slot, config)) is not { } held) continue;
            notice = DestinationHeldNotice;
            var required = StoredSrtRequirement(held);
            if (slot == StreamKeySlot.Also)
                (config.AlsoSendTo, config.AlsoServerUrl, config.AlsoSrtEncryptionRequired) = (held.Destination, held.ServerUrl, required);
            else (config.Destination, config.ServerUrl, config.SrtEncryptionRequired) = (held.Destination, held.ServerUrl, required);
        }

        return TrySaveSettings(config, advancedVisible) ?? notice;
    }

    private void PrepareStart(StreamConfig config, StreamPreferences prefs)
    {
        _heldAtStart.Clear();
        foreach (var slot in Slots)
        {
            SyncPending(slot);
            var shown = State(slot).Shown = StreamKeyTarget.Of(slot, config);
            if (HeldTarget(slot, shown) is not { } held) continue;
            _startRequired[slot] = SrtEncryption.Remember(shown.ServerUrl,
                slot == StreamKeySlot.Also ? config.AlsoSrtEncryptionRequired : config.SrtEncryptionRequired);
            WriteTarget(slot, held, prefs, StoredSrtRequirement(held));
            _heldAtStart.Add(slot);
        }
    }

    // A start that replaced or cleared the held key can store its destination after all.
    private string? FinishStart()
    {
        string? notice = null;
        foreach (var slot in _heldAtStart)
        {
            var state = State(slot);
            var problem = state.Legacy ? DestinationHeldNotice : SaveTarget(slot, state.Shown, _startRequired[slot]);
            if (problem != notice) notice = JoinNotices(notice, problem);
        }

        return notice;
    }

    // Keys from earlier versions belong wherever settings pointed at launch. Record that before
    // settings can point elsewhere; launch itself writes nothing. When that fails, only this
    // output keeps its stored destination, so every other setting still saves.
    private StreamKeyTarget? HeldTarget(StreamKeySlot slot, StreamKeyTarget wanted)
    {
        var state = State(slot);
        state.Shelf!.Settle();
        if (!state.Legacy || state.Saved is not { } owner) return null;
        if (state.OwnerUnknown)
        {
            // Never overwrite a binding that could not be read at launch.
            if (!StreamKeyBinding.TryRead(slot, out var bound)) return wanted.SameServer(owner) ? null : owner;
            if (bound is not null)
            {
                state.Saved = bound;
                state.Legacy = false;
                return null;
            }
        }

        if (StreamKeyBinding.TryHash(slot, out var hash) && (hash is null || StreamKeyBinding.TryWrite(slot, hash, owner)))
        {
            state.Legacy = false;
            return null;
        }

        return wanted.SameServer(owner) ? null : owner;
    }

    private static string PlainName(StreamKeySlot slot) => slot == StreamKeySlot.Also ? "second stream key" : "stream key";

    private static string SetAsideNotice(StreamKeySlot slot, StreamKeyTarget owner)
    {
        var where = owner.Destination is OutputDestination.Twitch or OutputDestination.YouTube
            ? owner.Destination
            // Only the host and port: paths and queries can carry secrets.
            : owner.Server is not null && Uri.TryCreate(owner.ServerUrl, UriKind.Absolute, out var uri)
                ? (uri.IsDefaultPort || uri.Port < 0 ? uri.Host : $"{uri.Host}:{uri.Port}")
                : "another server";
        return $"Your saved {PlainName(slot)} is for {where}. It comes back when you choose that again, and a new key you enter here replaces it.";
    }
}
