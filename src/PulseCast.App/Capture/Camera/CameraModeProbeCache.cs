namespace PulseCast.App.Capture.Camera;

/// <summary>
/// Caches Media Foundation mode probes by symbolic link. Probes run one at a time,
/// and a device claimed for capture is never opened for probing.
/// </summary>
internal sealed class CameraModeProbeCache
{
    private readonly object _gate = new();
    private readonly object _probeGate = new();
    private readonly Dictionary<string, CameraModeProbeResult> _cache = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _active = new(StringComparer.Ordinal);
    private readonly Func<string, CameraModeProbeResult> _probe;
    private string? _probingId;
    private TaskCompletionSource? _probingDone;

    public CameraModeProbeCache(Func<string, CameraModeProbeResult>? probe = null)
    {
        _probe = probe ?? WindowsCameraModeProbe.TryProbe;
    }

    /// <summary>
    /// Claims a device before capture opens it. The returned task completes once any
    /// probe already running on that device has released it.
    /// </summary>
    public Task Acquire(string deviceId)
    {
        lock (_gate)
        {
            _active[deviceId] = _active.GetValueOrDefault(deviceId) + 1;
            return string.Equals(_probingId, deviceId, StringComparison.Ordinal) && _probingDone is not null
                ? _probingDone.Task
                : Task.CompletedTask;
        }
    }

    public void Release(string deviceId)
    {
        lock (_gate)
        {
            if (!_active.TryGetValue(deviceId, out var count))
            {
                return;
            }

            if (count <= 1)
            {
                _active.Remove(deviceId);
            }
            else
            {
                _active[deviceId] = count - 1;
            }
        }
    }

    public bool IsActive(string deviceId)
    {
        lock (_gate)
        {
            return _active.ContainsKey(deviceId);
        }
    }

    public bool TryGetCached(string deviceId, out CameraModeProbeResult result)
    {
        lock (_gate)
        {
            return _cache.TryGetValue(deviceId, out result);
        }
    }

    /// <summary>Returns cached modes or probes once. Returns false when the device is claimed for capture.</summary>
    public bool TryGetOrProbe(string deviceId, out CameraModeProbeResult result)
    {
        result = CameraModeProbeResult.Empty;
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            return false;
        }

        lock (_probeGate)
        {
            TaskCompletionSource done;
            lock (_gate)
            {
                if (_cache.TryGetValue(deviceId, out result))
                {
                    return true;
                }

                result = CameraModeProbeResult.Empty;
                if (_active.ContainsKey(deviceId))
                {
                    return false;
                }

                done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _probingId = deviceId;
                _probingDone = done;
            }

            try
            {
                result = _probe(deviceId);
                lock (_gate)
                {
                    _cache[deviceId] = result;
                }

                return true;
            }
            finally
            {
                lock (_gate)
                {
                    _probingId = null;
                    _probingDone = null;
                }

                done.TrySetResult();
            }
        }
    }

    /// <summary>
    /// Drops entries for removed devices and failed probes, so a later refresh can retry
    /// a camera that was busy. Capture claims are kept until their owner releases them.
    /// </summary>
    public void PruneForRefresh(IEnumerable<string> deviceIds)
    {
        var keep = new HashSet<string>(deviceIds, StringComparer.Ordinal);
        lock (_gate)
        {
            foreach (var pair in _cache.ToArray())
            {
                if (!keep.Contains(pair.Key)
                    || (pair.Value.FailureHResult is not null && !_active.ContainsKey(pair.Key)))
                {
                    _cache.Remove(pair.Key);
                }
            }
        }
    }
}
