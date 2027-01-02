using System.Text.Json.Nodes;
using PulseCast.App.Models;

namespace PulseCast.App.Services;

internal sealed partial class UpdateRollbackStore
{
    /// <summary>
    /// An earlier version restores the settings after a rollback, so the snapshot is corrected
    /// here while this version still runs. Ciphertext is only read.
    /// </summary>
    public void KeepKeyDestinationsForRollback()
    {
        if (!Directory.Exists(SettingsDirectory)) return;
        var current = LoadChoices(Path.Combine(dataDirectory, AppDataPaths.ConfigFileName));
        var savedConfig = Path.Combine(SettingsDirectory, AppDataPaths.ConfigFileName);
        var hasPrimary = KeyMayExist(StreamKeySlot.Primary);
        var hasAlso = KeyMayExist(StreamKeySlot.Also);
        if (!File.Exists(savedConfig) || IsBlank(savedConfig))
        {
            var fresh = new JsonObject();
            if (KeepKeyDestinations(fresh, new StreamPreferences(), current, hasPrimary, hasAlso)) WriteAtomic(savedConfig, Serialize(fresh));
        }
        else if (LoadChoices(savedConfig) is { } before && ReadObject(savedConfig) is { } saved
                 && KeepKeyDestinations(saved, before, current, hasPrimary, hasAlso))
        {
            WriteAtomic(savedConfig, Serialize(saved));
        }
    }

    // Saved keys stay current across a rollback, so their destinations must too. Settings that
    // already point at the same place are left byte for byte.
    private bool KeepKeyDestinations(JsonObject saved, StreamPreferences before, StreamPreferences? current, bool hasPrimary, bool hasAlso)
    {
        var changed = false;
        foreach (var slot in new[] { StreamKeySlot.Primary, StreamKeySlot.Also })
        {
            var also = slot == StreamKeySlot.Also;
            if (!(also ? hasAlso : hasPrimary)) continue;
            if (current is not null && !(also ? current.SaveAlsoKeyForReuse : current.SaveKeyForReuse)) continue;

            var now = current is null ? null : Effective(slot, current);
            var wanted = now;
            // With unknown ownership, leave no server so an earlier version cannot send the key anywhere.
            if (!StreamKeyBinding.TryRead(slot, out var bound, dataDirectory)) wanted = StreamKeyTarget.Of(OutputDestination.CustomRtmp, string.Empty);
            else if (bound is { Sends: true } && (now is null || !bound.SameServer(now))) wanted = bound;
            // An output the user turned off stays off; only its unused address follows the key.
            if (now is { Sends: false }) wanted = now with { ServerUrl = wanted!.ServerUrl };
            if (wanted is null || wanted == Effective(slot, before)) continue;

            if (also)
            {
                Set(saved, "AlsoSendTo", wanted.Destination);
                Set(saved, "AlsoServerUrl", wanted.ServerUrl);
            }
            else
            {
                Set(saved, "Destination", wanted.Destination);
                Set(saved, "Platform", OutputDestination.ToPlatform(wanted.Destination));
                Set(saved, "ServerUrl", wanted.ServerUrl);
            }

            changed = true;
        }

        return changed;
    }

    private static StreamKeyTarget Effective(StreamKeySlot slot, StreamPreferences prefs)
    {
        var copy = new StreamPreferences
        {
            Destination = prefs.Destination,
            Platform = prefs.Platform,
            ServerUrl = prefs.ServerUrl,
            AlsoSendTo = prefs.AlsoSendTo,
            AlsoServerUrl = prefs.AlsoServerUrl
        };
        PreferencesSession.Normalize(copy);
        return StreamKeyTarget.Of(slot, copy);
    }

    private static void Set(JsonObject saved, string name, string value)
    {
        foreach (var key in saved.Select(p => p.Key).Where(k => k.Equals(name, StringComparison.OrdinalIgnoreCase)).ToArray())
        {
            saved.Remove(key);
        }

        saved[name] = value;
    }
}
