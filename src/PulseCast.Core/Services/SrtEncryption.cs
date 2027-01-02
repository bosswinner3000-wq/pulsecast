namespace PulseCast.App.Services;

/// <summary>
/// The SRT passphrase is never saved. Only the fact that one was used is kept, so a later
/// start cannot quietly send the stream unencrypted.
/// </summary>
public static class SrtEncryption
{
    public const string RequiredMessage =
        "This server used encryption before. Paste the full server address again, including its ?passphrase= part, or choose Send without encryption.";

    public const string SharedMessage =
        "Your other output uses encryption on this same server. Paste the full server address here too, including its ?passphrase= part, or use a different server.";

    public const string SpellingMessage =
        "Write the word passphrase in the server address in plain lowercase letters.";

    internal const string Key = "passphrase";

    public static bool HasPassphrase(string? serverUrl)
    {
        if (!IsSrt(serverUrl)) return false;
        var url = serverUrl!.Trim();
        var at = url.IndexOf('?');
        if (at < 0) return false;
        foreach (var pair in url[(at + 1)..].Split('#')[0].Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = pair.IndexOf('=');
            if (eq > 0 && eq < pair.Length - 1 && pair[..eq] == Key) return true;
        }

        return false;
    }

    /// <summary>What to remember for the next launch.</summary>
    internal static bool Remember(string? serverUrl, bool required) =>
        IsSrt(serverUrl) && (required || HasPassphrase(serverUrl));

    /// <summary>SRT ignores the path, so scheme, host, and port identify the server.</summary>
    internal static string Server(string? url) =>
        Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var uri)
            ? $"{uri.Scheme}://{uri.Host}:{uri.Port}"
            : url?.Trim() ?? string.Empty;

    /// <summary>The server's requirement can't be dropped while the other output encrypts to it.</summary>
    internal static bool EncryptedElsewhere(string? serverUrl, string? otherDestination, string? otherUrl) =>
        HasPassphrase(otherUrl)
        && OutputDestination.ResolveProtocol(otherDestination) == OutputProtocol.Srt
        && string.Equals(Server(serverUrl), Server(otherUrl), StringComparison.OrdinalIgnoreCase);

    internal static string? Validate(string? serverUrl, bool required, string? otherDestination, string? otherUrl) =>
        !required || HasPassphrase(serverUrl) ? null
        : EncryptedElsewhere(serverUrl, otherDestination, otherUrl) ? SharedMessage
        : RequiredMessage;

    /// <summary>True when a usable address is held back only by the missing passphrase.</summary>
    internal static bool Blocks(string? destination, string? serverUrl, bool required) =>
        required
        && OutputDestination.ResolveProtocol(destination) == OutputProtocol.Srt
        && !HasPassphrase(serverUrl)
        && Validation.StreamConfigValidator.ValidateUrl(serverUrl, OutputProtocol.Srt) is null;

    private static bool IsSrt(string? serverUrl) =>
        serverUrl?.Trim().StartsWith("srt:", StringComparison.OrdinalIgnoreCase) == true;
}
