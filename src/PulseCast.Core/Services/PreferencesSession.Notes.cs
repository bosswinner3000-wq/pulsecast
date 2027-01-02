using PulseCast.App.Models;

namespace PulseCast.App.Services;

/// <summary>Sound-only saving and read-only facts about keys kept for other servers.</summary>
internal sealed partial class PreferencesSession
{
    /// <summary>Saves only sound choices. An unreadable file and Safe Mode leave the file alone.</summary>
    public static bool TrySaveSound(SoundPreferences? sound)
    {
        if (SafeMode.IsActive) return false;
        try
        {
            if (!ConfigurationService.TryLoad(out var prefs)) return false;
            var clean = SoundPreferences.Normalize(sound);
            if (SoundPreferences.Normalize(prefs.Sound) == clean) return true;
            prefs.Sound = clean;
            ConfigurationService.Save(prefs);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>True when turning reuse off would delete a saved key that isn't for the shown server.</summary>
    public bool SavedKeyIsElsewhere(StreamKeySlot slot)
    {
        var state = State(slot);
        if (state.OwnerUnknown) return true;
        return (state.Pending ?? state.Saved) is { } saved && state.Shown.Sends && !saved.SameServer(state.Shown);
    }

    /// <summary>Where the saved key belongs, in plain words.</summary>
    public string SavedKeyPlace(StreamKeySlot slot) =>
        (State(slot).Pending ?? State(slot).Saved) is { Destination: OutputDestination.Twitch or OutputDestination.YouTube } saved
            ? saved.Destination
            : "another server";

    /// <summary>Lasting explanation for a key kept for another server, or null.</summary>
    public string? KeptKeyNote(StreamKeySlot slot, string shownKey)
    {
        var state = State(slot);
        if (!state.Shown.Sends) return null;
        if (SavedKeyIsElsewhere(slot))
        {
            if (state.OwnerUnknown) return $"Your saved {PlainName(slot)} is still stored on this PC.";
            var place = SavedKeyPlace(slot);
            return $"Your saved {PlainName(slot)} for {place} is still stored. Switch back to use it. A new key you enter here replaces it.";
        }

        return shownKey.Length == 0 && state.Shelf?.AsideKeys.Any() == true
            ? "Your key for the previous server is kept until you close PulseCast. Switch back to use it."
            : null;
    }
}
