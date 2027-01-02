using PulseCast.App.Capture;
using PulseCast.App.Services;

namespace PulseCast.App.Extensions;

/// <summary>
/// Loads first-party extensions and runs them behind the privacy cover of a preview slot.
/// See docs/MILESTONE-6.2.md.
/// </summary>
internal sealed class ExtensionHost : IDisposable
{
    internal const int MaxSide = 4096;

    private readonly PreviewFrameSlot _preview;
    private readonly Version _appVersion;
    private readonly object _loadGate = new();
    private readonly Dictionary<string, Entry> _loaded = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _problems = [];
    private volatile Entry[] _entries = [];
    private volatile bool _disposed;

    public ExtensionHost(PreviewFrameSlot preview, Version? appVersion = null)
    {
        _preview = preview ?? throw new ArgumentNullException(nameof(preview));
        _appVersion = appVersion ?? CompatibilityPolicy.AppVersion;
        _preview.Changed += OnPreviewChanged;
    }

    /// <summary>A host for this session with every built-in extension loaded.</summary>
    public static ExtensionHost LoadBuiltIn(StreamService service)
    {
        ArgumentNullException.ThrowIfNull(service);
        var host = new ExtensionHost(service.Preview);
        foreach (var definition in BuiltInExtensions.All) host.TryLoad(definition, out _);
        return host;
    }

    public IReadOnlyList<string> LoadedIds => _entries.Select(e => e.Id).ToArray();

    /// <summary>Plain sentences about extensions that were refused or stopped.</summary>
    public IReadOnlyList<string> Problems
    {
        get { lock (_problems) return _problems.ToArray(); }
    }

    public bool TryLoad(ExtensionDefinition definition, out string? reason)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var name = string.IsNullOrWhiteSpace(definition.Compatibility?.Name) ? "This extension" : definition.Compatibility.Name.Trim();

        lock (_loadGate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            var check = CompatibilityPolicy.CheckExtension(
                definition.Compatibility ?? new ExtensionCompatibility(name, null, null), _appVersion, SafeMode.IsActive);
            if (!check.Allowed) return Refuse(check.Reason!, out reason);
            if (string.IsNullOrWhiteSpace(definition.Id)) return Refuse($"{name} wasn't loaded because it has no ID.", out reason);
            if (_loaded.ContainsKey(definition.Id)) return Refuse($"{name} is already loaded.", out reason);

            Entry entry;
            try
            {
                var epoch = _preview.CoverEpoch;
                var extension = definition.Create();
                entry = new Entry(definition.Id, name, extension, epoch);
                if (extension is IExtensionSource source)
                {
                    entry.Width = source.Width;
                    entry.Height = source.Height;
                    if (!IsValidSize(entry.Width, entry.Height)) throw new InvalidOperationException();
                }
                else if (extension is not (IExtensionFilter or IExtensionOutput))
                {
                    throw new InvalidOperationException();
                }
            }
            catch (Exception)
            {
                return Refuse($"{name} wasn't loaded because it couldn't start.", out reason);
            }

            _loaded.Add(entry.Id, entry);
            _entries = [.. _entries, entry];
            Flush(entry);
        }

        reason = null;
        return true;
    }

    /// <summary>Outputs receive nothing until turned on here.</summary>
    public bool SetOutputEnabled(string id, bool enabled)
    {
        var entry = Find<IExtensionOutput>(id);
        if (entry is null) return false;
        try
        {
            lock (entry.Gate)
            {
                if (entry.Stopped || _disposed) return false;
                entry.OutputEnabled = enabled;
                if (!enabled) ClearNow(entry);
                return !entry.Stopped;
            }
        }
        finally
        {
            // Covers a privacy off or disposal that arrived while the lock was held.
            Flush(entry);
        }
    }

    public bool TryRenderSource(string id, out byte[] bgra, out int width, out int height)
    {
        bgra = [];
        width = height = 0;
        var entry = Find<IExtensionSource>(id);
        if (entry is null) return false;

        var buffer = new byte[entry.Width * entry.Height * 4];
        var rendered = false;
        if (!Run(entry, () => rendered = ((IExtensionSource)entry.Extension).TryRender(buffer)) || !rendered) return false;

        bgra = buffer;
        width = entry.Width;
        height = entry.Height;
        return true;
    }

    /// <summary>Filters a copy. On false the caller's picture is unchanged.</summary>
    public bool TryApplyFilter(string id, ReadOnlySpan<byte> bgra, int width, int height, out byte[] filtered)
    {
        filtered = [];
        var entry = Find<IExtensionFilter>(id);
        if (entry is null || !IsValidFrame(bgra, width, height)) return false;

        var epoch = _preview.CoverEpoch;
        var buffer = bgra[..(width * height * 4)].ToArray();
        if (!Run(entry, () => ((IExtensionFilter)entry.Extension).Apply(buffer, width, height), epoch)) return false;

        filtered = buffer;
        return true;
    }

    /// <summary>Hands the latest program picture to every output that is on. Returns how many got it.</summary>
    public int DeliverToOutputs()
    {
        var outputs = _entries.Where(e => e.Extension is IExtensionOutput && e.OutputEnabled && !e.Stopped).ToArray();
        if (outputs.Length == 0) return 0;

        var epoch = _preview.CoverEpoch;
        if (!_preview.TryGetLatest(out var frame, out var width, out var height)) return 0;

        var delivered = 0;
        foreach (var entry in outputs)
        {
            var sent = false;
            var ok = Run(entry, () =>
            {
                if (!entry.OutputEnabled) return;
                ((IExtensionOutput)entry.Extension).Receive(frame, width, height);
                sent = true;
            }, epoch);
            if (ok && sent) delivered++;
        }

        return delivered;
    }

    public void Dispose()
    {
        Entry[] entries;
        lock (_loadGate)
        {
            if (_disposed) return;
            _disposed = true;
            entries = _entries;
            _entries = [];
            _loaded.Clear();
        }

        _preview.Changed -= OnPreviewChanged;
        foreach (var entry in entries) Flush(entry);
    }

    private bool Run(Entry entry, Action call, long? frameEpoch = null)
    {
        var epoch = frameEpoch ?? _preview.CoverEpoch;
        var ok = false;
        try
        {
            lock (entry.Gate)
            {
                ClearIfStale(entry);
                if (entry.Stopped || !IsLive(epoch)) return false;
                try
                {
                    call();
                    ok = true;
                }
                catch (Exception)
                {
                    Stop(entry);
                }

                ok = ok && IsLive(epoch);
                ClearIfStale(entry);
            }
        }
        finally
        {
            // Covers a privacy off or disposal that arrived while this call held the lock.
            Flush(entry);
        }

        return ok && IsLive(epoch);
    }

    private bool IsLive(long epoch) =>
        !_disposed && !SafeMode.IsActive && !_preview.IsPrivacyCoverVisible && _preview.CoverEpoch == epoch;

    private void OnPreviewChanged()
    {
        foreach (var entry in _entries)
        {
            if (Volatile.Read(ref entry.ClearedEpoch) != _preview.CoverEpoch) Flush(entry);
        }
    }

    /// <summary>Never waits, so a slow extension can't hold up privacy off. A busy call clears when it ends.</summary>
    private void Flush(Entry entry)
    {
        while (true)
        {
            Interlocked.MemoryBarrier();
            if (!IsStale(entry) || !Monitor.TryEnter(entry.Gate)) return;
            try { ClearIfStale(entry); }
            finally { Monitor.Exit(entry.Gate); }
        }
    }

    private bool IsStale(Entry entry) =>
        !entry.Stopped && (_disposed || Volatile.Read(ref entry.ClearedEpoch) != _preview.CoverEpoch);

    private void ClearIfStale(Entry entry)
    {
        if (!IsStale(entry)) return;
        ClearNow(entry);
        if (_disposed) entry.Stopped = true;
    }

    private void ClearNow(Entry entry)
    {
        Volatile.Write(ref entry.ClearedEpoch, _preview.CoverEpoch);
        try { entry.Extension.Clear(); }
        catch (Exception) { Stop(entry, clear: false); }
    }

    // Exception text is left out because it could carry private details.
    private void Stop(Entry entry, bool clear = true)
    {
        entry.Stopped = true;
        entry.OutputEnabled = false;
        if (clear)
        {
            try { entry.Extension.Clear(); }
            catch (Exception) { }
        }

        lock (_problems) _problems.Add($"{entry.Name} stopped working and was turned off.");
    }

    private bool Refuse(string message, out string? reason)
    {
        lock (_problems) _problems.Add(message);
        reason = message;
        return false;
    }

    private Entry? Find<T>(string id) where T : IExtension =>
        _entries.FirstOrDefault(e => e.Extension is T && !e.Stopped && string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase));

    private static bool IsValidSize(int width, int height) => width is > 0 and <= MaxSide && height is > 0 and <= MaxSide;

    private static bool IsValidFrame(ReadOnlySpan<byte> bgra, int width, int height) =>
        IsValidSize(width, height) && bgra.Length >= width * height * 4;

    private sealed class Entry(string id, string name, IExtension extension, long epoch)
    {
        public readonly object Gate = new();
        public readonly string Id = id;
        public readonly string Name = name;
        public readonly IExtension Extension = extension;
        public long ClearedEpoch = epoch;
        public int Width;
        public int Height;
        public volatile bool OutputEnabled;
        public volatile bool Stopped;
    }
}
