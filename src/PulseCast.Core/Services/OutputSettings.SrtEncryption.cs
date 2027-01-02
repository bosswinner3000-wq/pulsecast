using PulseCast.App.Models;

namespace PulseCast.App.Services;

internal sealed partial class OutputSettings
{
    // Servers that need an SRT passphrase on either output in this window. Only the user's
    // choice removes one, so saving another address, whether or not that save works, cannot drop it.
    private HashSet<string>? _srtEncrypted;

    private static string Server(string? url) => SrtEncryption.Server(url);

    private HashSet<string> EncryptedServers
    {
        get
        {
            if (_srtEncrypted is null)
            {
                _srtEncrypted = new(StringComparer.OrdinalIgnoreCase);
                if (_loaded.SrtEncryptionRequired) _srtEncrypted.Add(Server(_loaded.ServerUrl));
                if (_loaded.AlsoSrtEncryptionRequired) _srtEncrypted.Add(Server(_loaded.AlsoServerUrl));
            }

            return _srtEncrypted;
        }
    }

    private bool RequiresSrtEncryption(string? url) =>
        SrtEncryption.Remember(url, true) && EncryptedServers.Contains(Server(url));

    private void ApplySrtEncryption(StreamConfig config)
    {
        config.SrtEncryptionRequired = RequiresSrtEncryption(config.ServerUrl);
        config.AlsoSrtEncryptionRequired = RequiresSrtEncryption(config.AlsoServerUrl);
    }

    /// <summary>Call when these settings are saved, so this window keeps requiring a passphrase used here.</summary>
    public void RememberSrtEncryption()
    {
        // An address left on an output that isn't using SRT does not count.
        if (SrtEncryption.HasPassphrase(ServerUrl) && OutputDestination.ResolveProtocol(Destination) == OutputProtocol.Srt)
            EncryptedServers.Add(Server(ServerUrl));
        if (SrtEncryption.HasPassphrase(AlsoServerUrl) && OutputDestination.ResolveProtocol(AlsoSendTo) == OutputProtocol.Srt)
            EncryptedServers.Add(Server(AlsoServerUrl));
    }

    /// <summary>Whether a saved address of this server must carry the encryption requirement.</summary>
    public bool SrtEncryptionToSave(string? url) =>
        RequiresSrtEncryption(url)
        || SrtEncryption.EncryptedElsewhere(url, Destination, ServerUrl)
        || SrtEncryption.EncryptedElsewhere(url, AlsoSendTo, AlsoServerUrl);

    /// <summary>The user chose to send to this SRT server without encryption.</summary>
    public void StopRequiringSrtEncryption(bool also) =>
        EncryptedServers.Remove(Server(also ? AlsoServerUrl : ServerUrl));
}
