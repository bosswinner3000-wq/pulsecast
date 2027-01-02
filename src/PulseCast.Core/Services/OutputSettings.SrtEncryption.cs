using PulseCast.App.Models;

namespace PulseCast.App.Services;

internal sealed partial class OutputSettings
{
    // Servers that need an SRT passphrase on either output in this window. Only the user's
    // choice removes one, so saving another address, whether or not that save works, cannot drop it.
    private HashSet<string>? _srtEncrypted;

    /// <summary>SRT ignores the path, so scheme, host, and port identify the server.</summary>
    private static string Server(string? url) =>
        Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var uri)
            ? $"{uri.Scheme}://{uri.Host}:{uri.Port}"
            : url?.Trim() ?? string.Empty;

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
        if (SrtEncryption.HasPassphrase(ServerUrl)) EncryptedServers.Add(Server(ServerUrl));
        if (SrtEncryption.HasPassphrase(AlsoServerUrl)) EncryptedServers.Add(Server(AlsoServerUrl));
    }

    /// <summary>The user chose to send to this SRT server without encryption.</summary>
    public void StopRequiringSrtEncryption(bool also) =>
        EncryptedServers.Remove(Server(also ? AlsoServerUrl : ServerUrl));
}
