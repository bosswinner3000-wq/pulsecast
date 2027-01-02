using PulseCast.App.Models;
using PulseCast.App.Validation;

namespace PulseCast.App.Services;

/// <summary>Preferences read at launch, with defaults and limits applied.</summary>
internal sealed record LoadedPreferences(StreamPreferences Preferences, bool Unreadable)
{
    /// <summary>Notice to show before the values are applied.</summary>
    public string? Notice => Unreadable ? PreferencesSession.UnreadableNotice : null;

    /// <summary>True when the second address was filled in because none was saved.</summary>
    public bool AlsoServerUrlWasBlank { get; init; }
}

/// <summary>Saved keys read at launch. A null key leaves the field as it is. Never log this.</summary>
internal sealed class RestoredStreamKeys(string? primaryKey, string? alsoKey, string? notice)
{
    public string? PrimaryKey { get; } = primaryKey;
    public string? AlsoKey { get; } = alsoKey;
    public string? Notice { get; } = notice;
}

/// <param name="ActivityNotice">Replaces the activity text when set.</param>
/// <param name="KeyNotice">Key problem that must stay visible after the launch details.</param>
internal sealed record StartSaveResult(string? ActivityNotice, string? KeyNotice);

/// <summary>
/// Preferences and saved-key behavior for one app session, independent of any UI toolkit.
/// The host owns the input fields and passes their current values in. Hosts must not call
/// <see cref="KeyEdited"/> or <see cref="TryChangeReuse"/> while applying restored values.
/// </summary>
internal sealed partial class PreferencesSession
{
    internal const string UnreadableNotice = "Could not read preferences; using defaults. Saved stream keys were kept.";
    internal const string ReuseSaveFailedNotice = "Could not save the Save key for reuse setting.";
    internal const string FirstRunSaveFailedNotice = "Could not save first-run state.";
    internal const string StartSaveFailedNotice = "Could not save preferences; continuing with start.";
    internal const string SettingsSaveFailedNotice = "Could not save settings. They apply to this session only.";
    private const string UnreadablePrefix = "Could not read preferences; using defaults.";
    private const string DefaultServerUrl = "rtmp://localhost/live";

    private readonly SlotState _primary = new();
    private readonly SlotState _also = new();

    /// <summary>Reads preferences and resolves the values a settings screen should show.</summary>
    public LoadedPreferences Load()
    {
        var unreadable = !ConfigurationService.TryLoad(out var preferences);
        if (unreadable)
        {
            preferences = new StreamPreferences();
            // Corrupt/unreadable prefs must not turn reuse off and wipe DPAPI blobs.
            // Infer reuse from existing ciphertext; restore when possible.
            preferences.SaveKeyForReuse = StreamKeyStore.MayExist(StreamKeySlot.Primary);
            preferences.SaveAlsoKeyForReuse = StreamKeyStore.MayExist(StreamKeySlot.Also);
        }

        if (SafeMode.IsActive) SafeMode.Simplify(preferences);
        var alsoBlank = string.IsNullOrWhiteSpace(preferences.AlsoServerUrl);
        Normalize(preferences);
        return new LoadedPreferences(preferences, unreadable) { AlsoServerUrlWasBlank = alsoBlank };
    }

    /// <summary>
    /// Applies defaults and limits in place. <see cref="StreamPreferences.LocalRecordingPath"/>
    /// becomes null when nothing was saved, so the host keeps its own default.
    /// </summary>
    internal static void Normalize(StreamPreferences preferences)
    {
        var destination = string.IsNullOrWhiteSpace(preferences.Destination)
            ? OutputDestination.FromPlatform(preferences.Platform, preferences.ServerUrl)
            : OutputDestination.NormalizeSaved(preferences.Destination);
        preferences.Destination = FindChoice(OutputDestination.All, destination) ?? OutputDestination.LocalTest;
        preferences.ServerUrl = OrDefault(preferences.ServerUrl,
            OutputSettingsRules.NeedsServerUrl(preferences.Destination) ? string.Empty : DefaultServerUrl);

        // Blank/unknown saved encoder → Windows, NOT Auto. Explicit Auto is preserved.
        preferences.Encoder = EncoderLabels.NormalizeSaved(preferences.Encoder);
        preferences.BitrateKbps = Math.Clamp(
            preferences.BitrateKbps, StreamConfigValidator.MinBitrateKbps, StreamConfigValidator.MaxBitrateKbps);
        preferences.RecordLocally = preferences.RecordLocally || OutputDestination.IsRecordOnly(preferences.Destination);
        if (string.IsNullOrWhiteSpace(preferences.LocalRecordingPath))
        {
            preferences.LocalRecordingPath = null;
        }

        preferences.AlsoSendTo = FindChoice(DualOutput.AlsoSendToChoices, OutputDestination.NormalizeSaved(preferences.AlsoSendTo)) ?? DualOutput.Off;
        preferences.AlsoServerUrl = string.IsNullOrWhiteSpace(preferences.AlsoServerUrl)
            ? OutputDestination.SuggestedServerUrl(preferences.AlsoSendTo) ?? string.Empty
            : preferences.AlsoServerUrl;

        preferences.ReplayBufferSeconds = ReplayBuffer.ClampSeconds(
            preferences.ReplayBufferSeconds <= 0 ? ReplayBuffer.DefaultSeconds : preferences.ReplayBufferSeconds);
        preferences.StudioTransition = StudioMode.DisplayName(StudioMode.ParseTransition(preferences.StudioTransition));

        var hotkeys = StudioHotkeys.CreateDefaults();
        preferences.HotkeyGoLive = OrDefault(preferences.HotkeyGoLive, hotkeys.GoLive);
        preferences.HotkeyStop = OrDefault(preferences.HotkeyStop, hotkeys.Stop);
        preferences.HotkeyMute = OrDefault(preferences.HotkeyMute, hotkeys.Mute);
        preferences.HotkeyLayoutSwitch = OrDefault(preferences.HotkeyLayoutSwitch, hotkeys.LayoutSwitch);
        preferences.HotkeySaveReplay = OrDefault(preferences.HotkeySaveReplay, hotkeys.SaveReplay);
        preferences.HotkeyTake = OrDefault(preferences.HotkeyTake, hotkeys.Take);
        preferences.TlsCaFilePath ??= string.Empty;
        preferences.Sound = SoundPreferences.Normalize(preferences.Sound);
    }

    /// <summary>Restores keys whose reuse is on and clears keys whose reuse is off.</summary>
    public RestoredStreamKeys RestoreKeys(LoadedPreferences loaded)
    {
        var preferences = loaded.Preferences;
        var primary = RestoreOrClear(StreamKeySlot.Primary, preferences.SaveKeyForReuse, out var primaryNotice);
        var also = RestoreOrClear(StreamKeySlot.Also, preferences.SaveAlsoKeyForReuse, out var alsoNotice);
        if (_bindKeys)
        {
            primary = PlaceRestored(StreamKeySlot.Primary, loaded, primary, ref primaryNotice);
            also = PlaceRestored(StreamKeySlot.Also, loaded, also, ref alsoNotice);
        }

        var notice = JoinNotices(primaryNotice, alsoNotice);
        if (notice is not null)
        {
            notice = JoinNotices(loaded.Unreadable ? UnreadablePrefix : null, notice);
        }

        if (string.IsNullOrEmpty(notice))
        {
            notice = preferences.LastSavedUtc is { } saved
                ? $"Loaded preferences (saved {saved.ToLocalTime():yyyy-MM-dd HH:mm})."
                : null;
        }

        return new RestoredStreamKeys(primary, also, notice);
    }

    /// <summary>
    /// Saves the reuse setting, then saves or clears that slot's key. Returns false when the
    /// setting could not be saved; the host must put the toggle back and keys stay untouched.
    /// </summary>
    public bool TryChangeReuse(StreamKeySlot slot, bool savePrimary, bool saveAlso, string? key, out string? notice)
    {
        var enabling = slot == StreamKeySlot.Also ? saveAlso : savePrimary;
        if (!TrySaveReuseFlags(savePrimary, saveAlso))
        {
            notice = ReuseSaveFailedNotice;
            return false;
        }

        // The destination follows only once the key is safely stored with it.
        notice = _bindKeys && enabling ? PersistEdited(slot, true, key) : Persist(slot, enabling, key);
        return true;
    }

    /// <summary>Call when the user changes a key. Returns the notice to show when saving fails.</summary>
    public string? KeyEdited(StreamKeySlot slot, bool enabled, string? key)
    {
        if (SafeMode.IsActive) return enabled ? SafeMode.ReadOnlyNotice : null;
        State(slot).RestoreUnresolved = false;
        if (_bindKeys) return PersistEdited(slot, enabled, key);
        return Persist(slot, enabled, key);
    }

    /// <summary>Saves preferences and keys for a launch. File errors never block the launch.</summary>
    public StartSaveResult SaveForStart(StreamConfig config, bool advancedVisible, bool savePrimary, bool saveAlso)
    {
        if (SafeMode.IsActive) return new StartSaveResult(null, null);

        try
        {
            var prefs = config.ToPreferences();
            prefs.AdvancedSettingsVisible = advancedVisible;
            prefs.FirstRunCompleted = true;
            prefs.SaveKeyForReuse = savePrimary;
            prefs.SaveAlsoKeyForReuse = saveAlso;
            if (_bindKeys) PrepareStart(config, prefs);
            ConfigurationService.Save(prefs);
            var primaryNotice = Persist(StreamKeySlot.Primary, savePrimary, config.StreamKey);
            var keyNotice = JoinNotices(primaryNotice, Persist(StreamKeySlot.Also, saveAlso, config.AlsoStreamKey));
            if (_bindKeys) keyNotice = JoinNotices(keyNotice, FinishStart());
            return new StartSaveResult(keyNotice, keyNotice);
        }
        catch (Exception saveEx) when (saveEx is IOException or UnauthorizedAccessException)
        {
            // Preferences are non-essential; a read-only install dir must not block streaming.
            return new StartSaveResult(StartSaveFailedNotice, JoinNotices(_primary.SaveNotice, _also.SaveNotice));
        }
    }

    /// <summary>
    /// Saves settings outside a launch. Reuse flags and first-run state stay as stored, and an
    /// unreadable file is left alone. Returns a notice on failure.
    /// </summary>
    public static string? TrySaveSettings(StreamConfig config, bool advancedVisible)
    {
        try
        {
            if (!ConfigurationService.TryLoad(out var existing)) return SettingsSaveFailedNotice;
            var prefs = config.ToPreferences();
            prefs.AdvancedSettingsVisible = advancedVisible;
            prefs.FirstRunCompleted = existing.FirstRunCompleted;
            prefs.SaveKeyForReuse = existing.SaveKeyForReuse;
            prefs.SaveAlsoKeyForReuse = existing.SaveAlsoKeyForReuse;
            ConfigurationService.Save(prefs);
            return null;
        }
        catch (Exception)
        {
            return SettingsSaveFailedNotice;
        }
    }

    /// <summary>Saves only the Advanced toggle, leaving every other stored value alone.</summary>
    public static string? TrySaveAdvancedVisible(bool advancedVisible)
    {
        try
        {
            if (!ConfigurationService.TryLoad(out var prefs)) return SettingsSaveFailedNotice;
            if (prefs.AdvancedSettingsVisible == advancedVisible) return null;
            prefs.AdvancedSettingsVisible = advancedVisible;
            ConfigurationService.Save(prefs);
            return null;
        }
        catch (Exception)
        {
            return SettingsSaveFailedNotice;
        }
    }

    /// <summary>Keeps a failed key save visible ahead of the launch details.</summary>
    public static string KeepKeyNoticeVisible(string? keyNotice, string activity) =>
        keyNotice is not null && activity != keyNotice ? JoinNotices(keyNotice, activity)! : activity;

    public static bool ShouldShowFirstRun() => !SafeMode.IsActive && !ConfigurationService.Load().FirstRunCompleted;

    /// <summary>Records that the guide was finished or skipped. Returns a notice on failure.</summary>
    public static string? CompleteFirstRun()
    {
        try
        {
            ConfigurationService.MarkFirstRunCompleted();
            return null;
        }
        catch (Exception)
        {
            // A failed preference write must not tear down the UI thread.
            return FirstRunSaveFailedNotice;
        }
    }

    private static bool TrySaveReuseFlags(bool savePrimary, bool saveAlso)
    {
        try
        {
            if (!ConfigurationService.TryLoad(out var prefs))
            {
                return false;
            }

            prefs.SaveKeyForReuse = savePrimary;
            prefs.SaveAlsoKeyForReuse = saveAlso;
            ConfigurationService.Save(prefs);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private string? RestoreOrClear(StreamKeySlot slot, bool enabled, out string? notice)
    {
        notice = null;
        if (!enabled)
        {
            if (!StreamKeyStore.Delete(slot))
            {
                notice = ClearFailedNotice(slot);
            }

            return null;
        }

        var state = State(slot);
        state.RestoreUnresolved = false;
        var loaded = StreamKeyStore.TryLoad(slot);
        if (loaded.Found)
        {
            return loaded.Key;
        }

        if (!loaded.Unreadable)
        {
            return null;
        }

        if (StreamKeyStore.MayExist(slot))
        {
            state.RestoreUnresolved = true;
            notice = $"Saved {KeyName(slot)} could not be read yet. It stays saved for the next try.";
        }
        else
        {
            notice = $"Saved {KeyName(slot)} could not be restored. Enter it again.";
        }

        return string.Empty;
    }

    private string? Persist(StreamKeySlot slot, bool enabled, string? key)
    {
        var state = State(slot);
        state.SaveNotice = PersistCore(slot, state, enabled, key);
        return state.SaveNotice;
    }

    private static string? PersistCore(StreamKeySlot slot, SlotState state, bool enabled, string? key)
    {
        if (enabled && string.IsNullOrEmpty(key) && (state.RestoreUnresolved || state.HeldElsewhere || state.OwnerUnknown))
        {
            return null;
        }

        if (!enabled || string.IsNullOrEmpty(key))
        {
            state.RestoreUnresolved = false;
            var cleared = StreamKeyStore.Delete(slot);
            // Ciphertext that survived a failed delete still belongs to its server.
            if (!cleared && StreamKeyStore.MayExist(slot)) return ClearFailedNotice(slot);
            state.Saved = null;
            state.Legacy = false;
            state.OwnerUnknown = false;
            state.Pending = null;
            return cleared ? null : ClearFailedNotice(slot);
        }

        var target = state.Shelf?.Owner;
        if (StreamKeyStore.TrySave(slot, key, target, out var error))
        {
            state.Saved = target;
            state.Legacy = false;
            state.OwnerUnknown = false;
            state.Pending = null;
            return null;
        }

        // Keep the previously saved ciphertext; a failed re-save must not wipe it.
        var notice = string.IsNullOrWhiteSpace(error)
            ? "Could not save the stream key encrypted. It stays in this session only."
            : error;
        if (File.Exists(StreamKeyStore.FilePath(slot)))
        {
            notice += $" The previously saved {KeyName(slot)} will come back next time you open PulseCast.";
        }
        else if (StreamKeyStore.MayExist(slot))
        {
            notice += $" If an older {KeyName(slot)} was saved, it may come back next time you open PulseCast.";
        }

        return notice;
    }

    private SlotState State(StreamKeySlot slot) => slot == StreamKeySlot.Also ? _also : _primary;

    private static string KeyName(StreamKeySlot slot) =>
        slot == StreamKeySlot.Also ? "also-send-to key" : "stream key";

    private static string ClearFailedNotice(StreamKeySlot slot) => $"Could not clear the saved {KeyName(slot)}.";

    private static string OrDefault(string? value, string fallback) =>
        string.IsNullOrWhiteSpace(value) ? fallback : value;

    // Case-insensitive, matching how the WinForms combo boxes looked up saved values.
    private static string? FindChoice(string[] choices, string? value) =>
        Array.Find(choices, choice => string.Equals(choice, value, StringComparison.CurrentCultureIgnoreCase));

    private static string? JoinNotices(string? first, string? second) =>
        string.IsNullOrEmpty(first) ? second
        : string.IsNullOrEmpty(second) ? first
        : first + " " + second;

    private sealed class SlotState
    {
        public bool RestoreUnresolved { get; set; }
        public string? SaveNotice { get; set; }
        public StreamKeyShelf? Shelf { get; set; }
        public StreamKeyTarget Shown { get; set; } = StreamKeyTarget.Of(string.Empty, string.Empty);
        public StreamKeyTarget? Saved { get; set; }
        public bool Legacy { get; set; }
        public bool OwnerUnknown { get; set; }

        /// <summary>Where the saved key should be bound once an earlier write can be retried.</summary>
        public StreamKeyTarget? Pending { get; set; }

        /// <summary>The saved key belongs to another server, so an empty field must not delete it.</summary>
        public bool HeldElsewhere => Shelf is not null && Saved is not null && !(Shown.Sends && Saved.SameServer(Shown));
    }
}
