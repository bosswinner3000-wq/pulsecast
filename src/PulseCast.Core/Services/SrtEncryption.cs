namespace PulseCast.App.Services;

/// <summary>
/// The SRT passphrase is never saved. Only the fact that one was used is kept, so a later
/// start cannot quietly send the stream unencrypted.
/// </summary>
public static class SrtEncryption
{
    public const string RequiredMessage =
        "This server used encryption before. Paste the full server address again, including its ?passphrase= part, or choose Send without encryption.";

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

    /// <summary>The requirement belongs to the saved server. Another server starts fresh.</summary>
    internal static bool StillRequired(string? requiredFor, string? currentUrl) =>
        requiredFor is not null && IsSrt(currentUrl)
        && string.Equals(
            ConfigurationService.SanitizePersistedServerUrl(requiredFor),
            ConfigurationService.SanitizePersistedServerUrl(currentUrl),
            StringComparison.OrdinalIgnoreCase);

    /// <summary>The server that needs encryption after <paramref name="serverUrl"/> is saved.</summary>
    internal static string? AfterSave(string? requiredFor, string? serverUrl) =>
        Remember(serverUrl, StillRequired(requiredFor, serverUrl))
            ? ConfigurationService.SanitizePersistedServerUrl(serverUrl)
            : null;

    internal static string? Validate(string? serverUrl, bool required) =>
        required && !HasPassphrase(serverUrl) ? RequiredMessage : null;

    /// <summary>True when a usable address is held back only by the missing passphrase.</summary>
    internal static bool Blocks(string? destination, string? serverUrl, bool required) =>
        required
        && OutputDestination.ResolveProtocol(destination) == OutputProtocol.Srt
        && Validate(serverUrl, required) is not null
        && Validation.StreamConfigValidator.ValidateUrl(serverUrl, OutputProtocol.Srt) is null;

    private static bool IsSrt(string? serverUrl) =>
        serverUrl?.Trim().StartsWith("srt:", StringComparison.OrdinalIgnoreCase) == true;
}
