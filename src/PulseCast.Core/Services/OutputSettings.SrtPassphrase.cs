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

    // Servers whose requirement the user dropped in this window and can bring back.
    private readonly HashSet<string> _srtDropped = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _alsoSrtDropped = new(StringComparer.OrdinalIgnoreCase);

    public static bool SameSrtServer(string a, string b) =>
        SrtEncryption.Remember(b, true) && string.Equals(Server(a), Server(b), StringComparison.OrdinalIgnoreCase);

    public void DropSrtEncryptionWithUndo(bool also)
    {
        var url = also ? AlsoServerUrl : ServerUrl;
        if (!RequiresSrtEncryption(also, url)) return;
        StopRequiringSrtEncryption(also);
        (also ? _alsoSrtDropped : _srtDropped).Add(Server(url));
    }

    public bool CanRequireSrtEncryptionAgain(bool also)
    {
        var url = also ? AlsoServerUrl : ServerUrl;
        var dropped = also ? _alsoSrtDropped : _srtDropped;
        if (dropped.Count == 0 || !SrtEncryption.Remember(url, true)) return false;
        if (RequiresSrtEncryption(also, url)) dropped.Remove(Server(url));
        return dropped.Contains(Server(url)) && !SrtEncryption.HasPassphrase(url);
    }

    public void RequireSrtEncryptionAgain(bool also)
    {
        if (!CanRequireSrtEncryptionAgain(also)) return;
        var server = Server(also ? AlsoServerUrl : ServerUrl);
        (also ? _alsoSrtDropped : _srtDropped).Remove(server);
        EncryptedServers(also).Add(server);
    }

    private static bool IsPassphrase(string pair) =>
        pair == SrtEncryption.Key || pair.StartsWith(SrtEncryption.Key + "=", StringComparison.Ordinal);

    private static (string Base, string[] Pairs) Split(string url)
    {
        var at = url.IndexOf('?');
        return at < 0 ? (url, []) : (url[..at], url[(at + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries));
    }
}
