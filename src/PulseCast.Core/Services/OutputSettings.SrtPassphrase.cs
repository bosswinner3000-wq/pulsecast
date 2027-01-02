namespace PulseCast.App.Services;

/// <summary>Edits the passphrase inside the in-memory SRT address, which is never saved.</summary>
internal sealed partial class OutputSettings
{
    public static bool IsSrt(string? destination) => OutputDestination.ResolveProtocol(destination) == OutputProtocol.Srt;

    public static bool CanHoldSrtPassphrase(string url) =>
        url.Trim().StartsWith("srt:", StringComparison.OrdinalIgnoreCase) && !url.Contains('#')
        && Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) && uri.Host.Length > 0;

    public static string SrtPassphraseIn(string url)
    {
        var pair = Split(url).Pairs.FirstOrDefault(IsPassphrase);
        return pair is null ? string.Empty : Uri.UnescapeDataString(pair[(SrtEncryption.Key.Length + 1)..]);
    }

    public static string WithSrtPassphrase(string url, string passphrase)
    {
        var (head, pairs) = Split(url);
        var kept = pairs.Where(p => !IsPassphrase(p)).ToList();
        if (passphrase.Length > 0) kept.Add(SrtEncryption.Key + "=" + Uri.EscapeDataString(passphrase));
        return kept.Count == 0 ? head.Trim() : head.Trim() + "?" + string.Join('&', kept);
    }

    public static bool SameSrtServer(string a, string b) => SrtEncryption.StillRequired(a, b);

    public void RequireSrtEncryptionAgain(bool also)
    {
        LoadSrtEncryption();
        if (also) _alsoSrtEncrypted = ConfigurationService.SanitizePersistedServerUrl(AlsoServerUrl);
        else _srtEncrypted = ConfigurationService.SanitizePersistedServerUrl(ServerUrl);
    }

    private static bool IsPassphrase(string pair) =>
        pair == SrtEncryption.Key || pair.StartsWith(SrtEncryption.Key + "=", StringComparison.Ordinal);

    private static (string Base, string[] Pairs) Split(string url)
    {
        var at = url.IndexOf('?');
        return at < 0 ? (url, []) : (url[..at], url[(at + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries));
    }
}
