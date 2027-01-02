using PulseCast.App.Models;

namespace PulseCast.App.Services;

/// <summary>Keeps the SRT encryption requirement with its server when one destination is written alone.</summary>
internal sealed partial class PreferencesSession
{
    private readonly Dictionary<StreamKeySlot, bool> _startRequired = [];

    /// <summary>Whether the host requires encryption for an address. Targets carry no passphrase.</summary>
    public Func<string, bool>? SrtEncryptionFor { get; set; }

    private bool RequiresSrt(StreamKeyTarget target, StreamPreferences stored) =>
        SrtEncryption.Remember(target.ServerUrl, SrtEncryptionFor?.Invoke(target.ServerUrl)
            ?? ((stored.SrtEncryptionRequired && target.SameServer(StreamKeyTarget.Of(StreamKeySlot.Primary, stored)))
                || (stored.AlsoSrtEncryptionRequired && target.SameServer(StreamKeyTarget.Of(StreamKeySlot.Also, stored)))));

    private bool StoredSrtRequirement(StreamKeyTarget target)
    {
        if (SrtEncryptionFor is { } known) return SrtEncryption.Remember(target.ServerUrl, known(target.ServerUrl));
        return ConfigurationService.TryLoad(out var stored) && RequiresSrt(target, stored);
    }

    private static void WriteTarget(StreamKeySlot slot, StreamKeyTarget target, StreamPreferences prefs, bool required)
    {
        target.ApplyTo(slot, prefs);
        if (slot == StreamKeySlot.Also) prefs.AlsoSrtEncryptionRequired = required;
        else prefs.SrtEncryptionRequired = required;
    }
}
