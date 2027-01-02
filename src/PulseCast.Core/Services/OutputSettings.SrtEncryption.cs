using PulseCast.App.Models;

namespace PulseCast.App.Services;

internal sealed partial class OutputSettings
{
    // Servers that need an SRT passphrase in this window. Only the user's choice removes one,
    // so saving another address, whether or not that save works, cannot drop it.
    private HashSet<string>? _srtEncrypted;
    private HashSet<string> _alsoSrtEncrypted = new(StringComparer.OrdinalIgnoreCase);

    private static string Server(string? url) => ConfigurationService.SanitizePersistedServerUrl(url);

    private HashSet<string> EncryptedServers(bool also)
    {
        if (_srtEncrypted is null)
        {
            _srtEncrypted = new(StringComparer.OrdinalIgnoreCase);
            if (_loaded.SrtEncryptionRequired) _srtEncrypted.Add(Server(_loaded.ServerUrl));
            if (_loaded.AlsoSrtEncryptionRequired) _alsoSrtEncrypted.Add(Server(_loaded.AlsoServerUrl));
        }

        return also ? _alsoSrtEncrypted : _srtEncrypted;
    }

    private bool RequiresSrtEncryption(bool also, string? url) =>
        SrtEncryption.Remember(url, true) && EncryptedServers(also).Contains(Server(url));

    private void ApplySrtEncryption(StreamConfig config)
    {
        config.SrtEncryptionRequired = RequiresSrtEncryption(false, config.ServerUrl);
        config.AlsoSrtEncryptionRequired = RequiresSrtEncryption(true, config.AlsoServerUrl);
    }

    /// <summary>Call when these settings are saved, so this window keeps requiring a passphrase used here.</summary>
    public void RememberSrtEncryption()
    {
        if (SrtEncryption.HasPassphrase(ServerUrl)) EncryptedServers(false).Add(Server(ServerUrl));
        if (SrtEncryption.HasPassphrase(AlsoServerUrl)) EncryptedServers(true).Add(Server(AlsoServerUrl));
    }

    /// <summary>The user chose to send to this SRT server without encryption.</summary>
    public void StopRequiringSrtEncryption(bool also) =>
        EncryptedServers(also).Remove(Server(also ? AlsoServerUrl : ServerUrl));
}
