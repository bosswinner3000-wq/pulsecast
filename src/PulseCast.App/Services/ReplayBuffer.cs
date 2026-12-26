namespace PulseCast.App.Services;

/// <summary>
/// Milestone 5.3 replay buffer — off until enabled. Circular window of recent output seconds
/// with a hard memory cap. Save writes the buffered window; live encoder soak is not claimed.
/// </summary>
public sealed class ReplayBuffer : IDisposable
{
    public const bool IsEnabledByDefault = false;
    public const int DefaultSeconds = 30;
    public const int MinSeconds = 5;
    public const int MaxSeconds = 300;
    public const int MaxBufferedBytes = 32 * 1024 * 1024;
    public const int SyntheticBytesPerSecond = 1024;

    /// <summary>
    /// Live multi-minute soak of save-replay under load is not claimed proven green here.
    /// </summary>
    public const string SoakHonesty =
        "Replay buffer save path is unit-tested; live soak of save-replay under load is not claimed proven green here.";

    private readonly object _gate = new();
    private readonly Queue<ReplayChunk> _chunks = new();
    private int _bufferedSeconds;
    private int _bufferedBytes;
    private bool _disposed;
    private string? _saveDirectoryOverride;

    public bool IsEnabled { get; private set; }
    public int Seconds { get; private set; } = DefaultSeconds;
    public int BufferedSeconds
    {
        get { lock (_gate) return _bufferedSeconds; }
    }

    public int BufferedBytes
    {
        get { lock (_gate) return _bufferedBytes; }
    }

    public string? LastSavedPath { get; private set; }

    /// <summary>Test hook so save-path checks do not depend on the Videos folder.</summary>
    internal string? SaveDirectoryOverride
    {
        get => _saveDirectoryOverride;
        set => _saveDirectoryOverride = value;
    }

    public void Enable(int seconds = DefaultSeconds)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        lock (_gate)
        {
            Seconds = ClampSeconds(seconds);
            IsEnabled = true;
            TrimUnlocked();
        }
    }

    public void Disable()
    {
        lock (_gate)
        {
            IsEnabled = false;
            ClearUnlocked();
        }
    }

    public void AdmitSyntheticSeconds(int seconds)
    {
        if (seconds <= 0)
        {
            return;
        }

        var payload = new byte[SyntheticBytesPerSecond];
        for (var i = 0; i < seconds; i++)
        {
            Admit(payload, TimeSpan.FromSeconds(1));
        }
    }

    public void Admit(ReadOnlySpan<byte> payload, TimeSpan duration)
    {
        if (_disposed || payload.Length == 0 || duration <= TimeSpan.Zero)
        {
            return;
        }

        lock (_gate)
        {
            if (!IsEnabled || _disposed)
            {
                return;
            }

            var copy = payload.ToArray();
            if (copy.Length > MaxBufferedBytes)
            {
                copy = copy.AsSpan(0, MaxBufferedBytes).ToArray();
            }

            _chunks.Enqueue(new ReplayChunk(copy, duration));
            _bufferedBytes += copy.Length;
            _bufferedSeconds += Math.Max(1, (int)Math.Ceiling(duration.TotalSeconds));
            TrimUnlocked();
        }
    }

    public bool TrySaveReplay(out string? path, out string? error)
        => TrySaveReplay(requestedPath: null, out path, out error);

    public bool TrySaveReplay(string? requestedPath, out string? path, out string? error)
    {
        path = null;
        if (_disposed)
        {
            error = "Replay buffer is disposed.";
            return false;
        }

        if (!IsEnabled)
        {
            error = "Replay buffer is off — enable it before saving a replay.";
            return false;
        }

        byte[] snapshot;
        lock (_gate)
        {
            if (_bufferedSeconds <= 0 || _chunks.Count == 0)
            {
                error = "Replay buffer is empty — wait for content before saving.";
                return false;
            }

            snapshot = SnapshotUnlocked();
        }

        if (!TryResolveSavePath(requestedPath, out var resolved, out error))
        {
            return false;
        }

        try
        {
            var directory = Path.GetDirectoryName(resolved);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllBytes(resolved, snapshot);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            error = "Could not write the replay file.";
            return false;
        }

        path = resolved;
        LastSavedPath = resolved;
        error = null;
        return true;
    }

    public void Flush()
    {
        lock (_gate)
        {
            ClearUnlocked();
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            IsEnabled = false;
            ClearUnlocked();
        }
    }

    public static int ClampSeconds(int seconds)
    {
        if (seconds < MinSeconds) return MinSeconds;
        if (seconds > MaxSeconds) return MaxSeconds;
        return seconds;
    }

    public static string DefaultReplayDirectory()
    {
        var videos = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
        if (string.IsNullOrWhiteSpace(videos))
        {
            videos = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "Videos");
        }

        return Path.Combine(videos, "PulseCast");
    }

    public bool TryResolveSavePath(string? requestedPath, out string fullPath, out string? error)
    {
        var root = Path.GetFullPath(string.IsNullOrWhiteSpace(_saveDirectoryOverride)
            ? DefaultReplayDirectory()
            : _saveDirectoryOverride);

        string candidate;
        if (string.IsNullOrWhiteSpace(requestedPath))
        {
            candidate = Path.Combine(root, $"replay-{DateTime.UtcNow:yyyyMMdd-HHmmss}.mp4");
        }
        else
        {
            var trimmed = requestedPath.Trim();
            if (trimmed.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
            {
                fullPath = string.Empty;
                error = "Replay path contains invalid characters.";
                return false;
            }

            candidate = Path.IsPathRooted(trimmed)
                ? trimmed
                : Path.Combine(root, trimmed);
        }

        try
        {
            fullPath = Path.GetFullPath(candidate);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            fullPath = string.Empty;
            error = "Replay path is invalid.";
            return false;
        }

        var fileName = Path.GetFileName(fullPath);
        if (string.IsNullOrWhiteSpace(fileName)
            || fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            error = "Replay filename contains invalid characters.";
            return false;
        }

        var rootPrefix = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        if (!fullPath.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(fullPath, root, StringComparison.OrdinalIgnoreCase))
        {
            error = "Replay path must stay inside the PulseCast replay folder.";
            return false;
        }

        if (fullPath.Contains("..", StringComparison.Ordinal))
        {
            error = "Replay path must not contain parent-directory segments.";
            return false;
        }

        error = null;
        return true;
    }

    private void TrimUnlocked()
    {
        var maxSeconds = Seconds;
        while (_chunks.Count > 0
               && (_bufferedSeconds > maxSeconds || _bufferedBytes > MaxBufferedBytes))
        {
            var oldest = _chunks.Dequeue();
            _bufferedBytes -= oldest.Payload.Length;
            _bufferedSeconds -= Math.Max(1, (int)Math.Ceiling(oldest.Duration.TotalSeconds));
            if (_bufferedBytes < 0) _bufferedBytes = 0;
            if (_bufferedSeconds < 0) _bufferedSeconds = 0;
        }
    }

    private void ClearUnlocked()
    {
        _chunks.Clear();
        _bufferedSeconds = 0;
        _bufferedBytes = 0;
    }

    private byte[] SnapshotUnlocked()
    {
        var total = _bufferedBytes;
        var snapshot = new byte[total];
        var offset = 0;
        foreach (var chunk in _chunks)
        {
            Buffer.BlockCopy(chunk.Payload, 0, snapshot, offset, chunk.Payload.Length);
            offset += chunk.Payload.Length;
        }

        return snapshot;
    }

    private readonly record struct ReplayChunk(byte[] Payload, TimeSpan Duration);
}
