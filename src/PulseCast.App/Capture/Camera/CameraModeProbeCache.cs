namespace PulseCast.App.Capture.Camera;

/// <summary>
/// Caches Media Foundation mode probes by symbolic link. Active capture devices are never
/// re-opened for probing; callers enrich the hub list on a worker after enumeration.
/// </summary>
internal sealed class CameraModeProbeCache
{
    private readonly object _gate = new();
    private readonly Dictionary<string, CameraModeProbeResult> _cache = new(StringComparer.Ordinal);
    private readonly HashSet<string> _activeIds = new(StringComparer.Ordinal);
    private readonly Func<string, CameraModeProbeResult> _probe;

    public CameraModeProbeCache(Func<string, CameraModeProbeResult>? probe = null)
    {
        _probe = probe ?? WindowsCameraModeProbe.TryProbe;
    }

    public void SetActive(string deviceId, bool active)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            return;
        }

        lock (_gate)
        {
            if (active)
            {
                _activeIds.Add(deviceId);
            }
            else
            {
                _activeIds.Remove(deviceId);
            }
        }
    }

    public bool IsActive(string deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            return false;
        }

        lock (_gate)
        {
            return _activeIds.Contains(deviceId);
        }
    }

    public bool TryGetCached(string deviceId, out CameraModeProbeResult result)
    {
        result = CameraModeProbeResult.Empty;
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            return false;
        }

        lock (_gate)
        {
            if (_cache.TryGetValue(deviceId, out result))
            {
                return true;
            }
        }

        return false;
    }

    public CameraModeProbeResult GetOrProbe(string deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            return CameraModeProbeResult.Empty;
        }

        lock (_gate)
        {
            if (_cache.TryGetValue(deviceId, out var cached))
            {
                return cached;
            }

            if (_activeIds.Contains(deviceId))
            {
                // Never open a camera that is already capturing just to list its modes.
                return CameraModeProbeResult.Empty;
            }
        }

        var probed = _probe(deviceId);
        lock (_gate)
        {
            if (_activeIds.Contains(deviceId))
            {
                return _cache.TryGetValue(deviceId, out var cached)
                    ? cached
                    : CameraModeProbeResult.Empty;
            }

            _cache[deviceId] = probed;
            return probed;
        }
    }

    public void RetainOnly(IEnumerable<string> deviceIds)
    {
        var keep = new HashSet<string>(
            deviceIds.Where(id => !string.IsNullOrWhiteSpace(id)),
            StringComparer.Ordinal);
        lock (_gate)
        {
            foreach (var key in _cache.Keys.Where(id => !keep.Contains(id)).ToArray())
            {
                _cache.Remove(key);
            }

            foreach (var key in _activeIds.Where(id => !keep.Contains(id)).ToArray())
            {
                _activeIds.Remove(key);
            }
        }
    }
}
