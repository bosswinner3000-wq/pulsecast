using System.Security.Cryptography;
using System.Text.Json;
using PulseCast.App.Models;

namespace PulseCast.App.Services;

/// <summary>The destination and server a stream key belongs to. Holds no secret.</summary>
internal sealed record StreamKeyTarget(string Destination, string ServerUrl)
{
    public static StreamKeyTarget Of(string? destination, string? serverUrl) =>
        new(OutputDestination.NormalizeSaved(destination?.Trim() ?? string.Empty),
            ConfigurationService.SanitizePersistedServerUrl(serverUrl));

    public static StreamKeyTarget Of(StreamKeySlot slot, StreamPreferences prefs) =>
        slot == StreamKeySlot.Also ? Of(prefs.AlsoSendTo, prefs.AlsoServerUrl) : Of(prefs.Destination, prefs.ServerUrl);

    public static StreamKeyTarget Of(StreamKeySlot slot, StreamConfig config) =>
        slot == StreamKeySlot.Also ? Of(config.AlsoSendTo, config.AlsoServerUrl) : Of(config.Destination, config.ServerUrl);

    /// <summary>False for choices that send nothing to a server.</summary>
    public bool Sends => VerticalRecording.NeedsPublishDetails(Destination);

    /// <summary>Scheme, host, and port, or null while the address names no server.</summary>
    public string? Server =>
        Uri.TryCreate(ServerUrl, UriKind.Absolute, out var uri) && uri.Host.Length > 0
            && uri.Scheme is "rtmp" or "rtmps" or "rtmpt" or "rtmpts" or "srt" or "https" or "http"
            ? $"{uri.Scheme}://{uri.Host.ToLowerInvariant()}:{uri.Port}"
            : null;

    public bool SameServer(StreamKeyTarget other) =>
        Server is { } server ? server == other.Server
        : other.Server is null && Destination == other.Destination && ServerUrl == other.ServerUrl;

    public void ApplyTo(StreamKeySlot slot, StreamPreferences prefs)
    {
        if (slot == StreamKeySlot.Also)
        {
            prefs.AlsoSendTo = Destination;
            prefs.AlsoServerUrl = ServerUrl;
            return;
        }

        prefs.Destination = Destination;
        prefs.Platform = OutputDestination.ToPlatform(Destination);
        prefs.ServerUrl = ServerUrl;
    }
}

/// <summary>
/// Records which server each saved key belongs to, beside its ciphertext. The ciphertext keeps
/// its old format so earlier versions still read it. Each entry names a hash of the ciphertext
/// it describes, so a key rewritten by an earlier version reads as unbound.
/// </summary>
internal static class StreamKeyBinding
{
    private sealed record Entry(string Ciphertext, string Destination, string ServerUrl, bool Unknown = false);

    internal static string FileName(StreamKeySlot slot) =>
        slot == StreamKeySlot.Also ? "pulsecast.also.streamkey-server" : "pulsecast.streamkey-server";

    private static string PathFor(StreamKeySlot slot, string? directory = null) =>
        Path.Combine(directory ?? StreamKeyStore.StorageDirectory, FileName(slot));

    internal static string Hash(byte[] ciphertext) => Convert.ToHexString(SHA256.HashData(ciphertext));

    /// <summary>False when the ciphertext may exist but cannot be read. A missing file gives a null hash.</summary>
    internal static bool TryHash(StreamKeySlot slot, out string? hash, string? directory = null)
    {
        hash = null;
        if (!TryReadBytes(Path.Combine(directory ?? StreamKeyStore.StorageDirectory, StreamKeyStore.FileName(slot)), out var bytes)) return false;
        if (bytes is not null) hash = Hash(bytes);
        return true;
    }

    /// <summary>The bound server, or null when there is none or it cannot be read.</summary>
    internal static StreamKeyTarget? Read(StreamKeySlot slot, string? directory = null) =>
        TryRead(slot, out var target, directory) ? target : null;

    /// <summary>
    /// False when ownership is uncertain. True with a null target means a key saved by an earlier version.
    /// </summary>
    internal static bool TryRead(StreamKeySlot slot, out StreamKeyTarget? target, string? directory = null)
    {
        target = null;
        if (!TryReadEntries(PathFor(slot, directory), out var entries)) return false;
        if (entries.Length == 0) return true;
        if (!TryHash(slot, out var hash, directory)) return false;
        var entry = entries.FirstOrDefault(e => e.Ciphertext == hash);
        if (entry is { Unknown: true }) return false;
        if (entry is not null) target = StreamKeyTarget.Of(entry.Destination, entry.ServerUrl);
        return true;
    }

    /// <summary>Binds <paramref name="hash"/> and keeps the entry of the ciphertext still on disk.</summary>
    internal static bool TryWrite(StreamKeySlot slot, string hash, StreamKeyTarget target)
    {
        if (SafeMode.IsActive) return false;
        var path = PathFor(slot);
        try
        {
            // Without knowing the current pair, replacing this file could orphan it.
            if (!TryHash(slot, out var current) || !TryReadBytes(path, out var bytes)) return false;
            // A damaged file leaves the current key's owner unknown in case replacing that key fails.
            var entries = Parse(bytes) ?? (current is null ? [] : [new Entry(current, string.Empty, string.Empty, Unknown: true)]);
            var entry = new Entry(hash, target.Destination, target.ServerUrl);
            if (entries.Length == 1 && entries[0] == entry) return true;
            var kept = entries.Where(e => e.Ciphertext == current && e.Ciphertext != hash).Take(1);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path + ".tmp", JsonSerializer.SerializeToUtf8Bytes(kept.Prepend(entry).ToArray()));
            File.Move(path + ".tmp", path, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool TryReadBytes(string path, out byte[]? bytes)
    {
        bytes = null;
        try
        {
            bytes = File.ReadAllBytes(path);
            return true;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool TryReadEntries(string path, out Entry[] entries)
    {
        entries = [];
        if (!TryReadBytes(path, out var bytes)) return false;
        if (Parse(bytes) is not { } parsed) return false;
        entries = parsed;
        return true;
    }

    private static Entry[]? Parse(byte[]? bytes)
    {
        if (bytes is null) return [];
        try
        {
            var entries = JsonSerializer.Deserialize<Entry[]>(bytes);
            return entries is not null && entries.All(e => e is { Ciphertext: not null, Destination: not null, ServerUrl: not null })
                ? entries
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    internal static void Delete(StreamKeySlot slot)
    {
        if (SafeMode.IsActive) return;
        try
        {
            var path = PathFor(slot);
            if (File.Exists(path)) File.Delete(path);
            if (File.Exists(path + ".tmp")) File.Delete(path + ".tmp");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A leftover entry matches no ciphertext.
        }
    }

}

/// <summary>
/// Keys typed in this session, one per server. Moving to another server sets the shown key
/// aside in memory and brings back the one that belongs there. Never log this.
/// </summary>
internal sealed class StreamKeyShelf
{
    private readonly List<(StreamKeyTarget Owner, string Key)> _aside = [];
    private StreamKeyTarget _shown = StreamKeyTarget.Of(string.Empty, string.Empty);
    private StreamKeyTarget? _owner;
    private bool _awaitingServer;

    /// <summary>Where the shown key belongs.</summary>
    public StreamKeyTarget Owner => _owner ?? _shown;

    public IEnumerable<string> AsideKeys => _aside.Select(a => a.Key);

    /// <summary>Places a restored key. Returns the key to show.</summary>
    public string Restore(StreamKeyTarget shown, StreamKeyTarget owner, string key)
    {
        _shown = shown;
        _aside.Clear();
        _awaitingServer = false;
        _owner = owner;
        if (key.Length == 0)
        {
            _owner = null;
            return key;
        }

        _awaitingServer = Unaddressed(owner);
        if (!shown.Sends || owner.SameServer(shown)) return key;
        _aside.Add((owner, key));
        _owner = null;
        _awaitingServer = false;
        return string.Empty;
    }

    /// <summary>The user typed <paramref name="key"/> for the shown server.</summary>
    public void Edited(string key)
    {
        if (key.Length == 0)
        {
            _owner = null;
            _awaitingServer = false;
            return;
        }

        if (!_shown.Sends && _owner is not null) return;
        _owner = _shown;
        _awaitingServer = _shown.Sends && _shown.Server is null;
    }

    /// <summary>Ends the wait for a server, so later address edits count as a move.</summary>
    public void Settle()
    {
        if (_awaitingServer && _shown.Server is not null) _awaitingServer = false;
    }

    /// <summary>True while a key typed before its address follows that address.</summary>
    public bool AwaitingServer => _awaitingServer;

    /// <summary>Moves to another destination or address. Returns the key to show there.</summary>
    public string Move(StreamKeyTarget next, string key)
    {
        var previous = _shown;
        _shown = next;
        if (!next.Sends)
        {
            Settle();
            return key;
        }

        if (key.Length > 0)
        {
            var owner = _owner ?? previous;
            if (_awaitingServer && previous.Sends && previous.Destination == next.Destination)
            {
                _owner = next;
                return key;
            }

            if (owner.SameServer(next))
            {
                _owner = next;
                _awaitingServer = Unaddressed(next);
                return key;
            }

            PutAside(owner, key);
        }

        _awaitingServer = false;
        _owner = null;
        var index = _aside.FindIndex(a => a.Owner.SameServer(next));
        if (index < 0) return string.Empty;
        var found = _aside[index].Key;
        _aside.RemoveAt(index);
        _owner = next;
        _awaitingServer = Unaddressed(next);
        return found;
    }

    // Only a key that never had any address may adopt the first one entered later.
    private static bool Unaddressed(StreamKeyTarget target) => target.Sends && target.ServerUrl.Length == 0;

    private void PutAside(StreamKeyTarget owner, string key)
    {
        _aside.RemoveAll(a => a.Owner.SameServer(owner));
        _aside.Insert(0, (owner, key));
    }
}
