namespace PulseCast.App.Services;

/// <summary>
/// Milestone 5.3 replay buffer — off until enabled. Circular window of recent output seconds
/// storing JPEG frames under a hard memory cap. Save muxes a playable MP4 through FFmpeg.
/// </summary>
public sealed partial class ReplayBuffer : IDisposable
{
    public const bool IsEnabledByDefault = false;
    public const int DefaultSeconds = 30;
    public const int MinSeconds = 5;
    public const int MaxSeconds = 300;
    public const int MaxBufferedBytes = 128 * 1024 * 1024;
    public const int SyntheticWidth = 16;
    public const int SyntheticHeight = 16;

    public const string MemoryCapHonesty =
        "Replay keeps JPEG frames for the configured seconds, or until the 128 MiB memory cap is reached, whichever comes first.";

    /// <summary>
    /// Live multi-minute soak of save-replay under load is not claimed proven green here.
    /// </summary>
    public const string SoakHonesty =
        "Replay buffer save muxes a playable MP4 through FFmpeg when FFmpeg is present; live soak of save-replay under load is not claimed proven green here.";

    private static readonly HashSet<string> ReservedDeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    private readonly object _gate = new();
    private readonly List<ReplayJpegFrame> _chunks = new();
    private const string ClearedWhileSaving = "The replay was cleared while saving, so nothing was saved.";

    private readonly FfmpegReplayMp4Muxer _defaultMuxer = new();
    private double _bufferedSeconds;
    private int _bufferedBytes;
    private bool _disposed;
    private int _epoch;
    private string? _saveDirectoryOverride;
    private IReplayMp4Muxer? _muxerOverride;
    private string? _lastSavedPath;

    /// <summary>Test hook to hold JPEG encode so Flush can race an in-flight admit.</summary>
    internal Action? BeforeEncodeForTests { get; set; }

    /// <summary>Names the encoder the live stream uses, so saving can reuse a hardware one.</summary>
    internal Func<string?>? StreamEncoder
    {
        get => _defaultMuxer.StreamEncoder;
        set => _defaultMuxer.StreamEncoder = value;
    }

    public bool IsEnabled { get; private set; }
    public int Seconds { get; private set; } = DefaultSeconds;

    public double BufferedDurationSeconds
    {
        get { lock (_gate) return _bufferedSeconds; }
    }

    public int BufferedSeconds
    {
        get { lock (_gate) return (int)Math.Floor(_bufferedSeconds + 1e-9); }
    }

    public int BufferedBytes
    {
        get { lock (_gate) return _bufferedBytes; }
    }

    public int BufferedFrameCount
    {
        get { lock (_gate) return _chunks.Count; }
    }

    public string? LastSavedPath
    {
        get { lock (_gate) return _lastSavedPath; }
    }

    /// <summary>Test hook so save-path checks do not depend on the Videos folder.</summary>
    internal string? SaveDirectoryOverride
    {
        get => _saveDirectoryOverride;
        set => _saveDirectoryOverride = value;
    }

    /// <summary>Test hook so save-path tests can mux without requiring FFmpeg.</summary>
    internal IReplayMp4Muxer? MuxerOverride
    {
        get => _muxerOverride;
        set => _muxerOverride = value;
    }

    public void Enable(int seconds = DefaultSeconds)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        lock (_gate)
        {
            Seconds = ClampSeconds(seconds);
            IsEnabled = true;
            if (_hasTimedFrames && _chunks.Count > 0 && _chunks[^1].Duration.TotalSeconds > Seconds)
            {
                SetTailDurationUnlocked(_chunks[^1].Duration);
            }

            TrimUnlocked();
        }
    }

    public void Disable()
    {
        lock (_gate)
        {
            IsEnabled = false;
            _epoch++;
            ClearUnlocked();
        }
    }

    public void AdmitSyntheticSeconds(int seconds)
    {
        if (seconds <= 0)
        {
            return;
        }

        var bgra = ReplayJpeg.SolidBgra(SyntheticWidth, SyntheticHeight, 32, 64, 96);
        for (var i = 0; i < seconds; i++)
        {
            AdmitFrame(bgra, SyntheticWidth, SyntheticHeight, TimeSpan.FromSeconds(1));
        }
    }

    public void Admit(ReadOnlySpan<byte> payload, TimeSpan duration)
        => AdmitFrame(payload, SyntheticWidth, SyntheticHeight, duration);

    public void AdmitFrame(ReadOnlySpan<byte> bgra, int width, int height, TimeSpan duration)
    {
        if (_disposed || bgra.Length == 0 || duration <= TimeSpan.Zero || width <= 0 || height <= 0)
        {
            return;
        }

        int epoch;
        lock (_gate)
        {
            if (!IsEnabled || _disposed)
            {
                return;
            }

            epoch = _epoch;
        }

        BeforeEncodeForTests?.Invoke();

        byte[] jpeg;
        try
        {
            jpeg = ReplayJpeg.EncodeBgra(bgra, width, height);
        }
        catch
        {
            return;
        }

        lock (_gate)
        {
            if (!IsEnabled || _disposed || epoch != _epoch)
            {
                return;
            }

            _tailOpen = false;
            AppendUnlocked(new ReplayJpegFrame(jpeg, duration, width, height));
        }
    }

    public bool TrySaveReplay(out string? path, out string? error)
        => TrySaveReplay(requestedPath: null, out path, out error);

    private int _savesInFlight;

    internal bool IsSaving => Volatile.Read(ref _savesInFlight) > 0;

    public bool TrySaveReplay(string? requestedPath, out string? path, out string? error)
    {
        Interlocked.Increment(ref _savesInFlight);
        try
        {
            return TrySaveReplayCore(requestedPath, out path, out error);
        }
        finally
        {
            Interlocked.Decrement(ref _savesInFlight);
        }
    }

    private bool TrySaveReplayCore(string? requestedPath, out string? path, out string? error)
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

        ReplayJpegFrame[] snapshot;
        int epoch;
        var timed = false;
        double frameRate;
        lock (_gate)
        {
            WaitForPendingEncodesUnlocked(SaveDrainTimeout);
            ExtendTailUnlocked(Now());
            if (_chunks.Count == 0 || _bufferedSeconds <= 0)
            {
                error = "Replay buffer is empty — wait for content before saving.";
                return false;
            }

            snapshot = _chunks.ToArray();
            epoch = _epoch;
            timed = _hasTimedFrames;
            frameRate = _timedFrameRate;
        }

        if (timed)
        {
            snapshot = ResampleToConstantRate(snapshot, frameRate);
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
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            error = "Could not create the replay folder.";
            return false;
        }

        var muxer = _muxerOverride ?? _defaultMuxer;
        var muxed = muxer is FfmpegReplayMp4Muxer ffmpeg
            ? ffmpeg.TryMux(snapshot, resolved, () => Epoch != epoch, out error)
            : muxer.TryMux(snapshot, resolved, out error);
        if (!muxed)
        {
            TryDelete(resolved);
            if (muxer is FfmpegReplayMp4Muxer && Epoch != epoch)
            {
                error = ClearedWhileSaving;
            }

            return false;
        }

        if (!FfmpegReplayMp4Muxer.LooksLikeMp4(resolved))
        {
            TryDelete(resolved);
            error = "Replay save did not produce a playable MP4 container.";
            return false;
        }

        lock (_gate)
        {
            if (epoch == _epoch)
            {
                _lastSavedPath = resolved;
                path = resolved;
            }
        }

        if (path is null)
        {
            TryDelete(resolved);
            error = ClearedWhileSaving;
            return false;
        }

        error = null;
        return true;
    }

    public void Flush()
    {
        lock (_gate)
        {
            _epoch++;
            ClearUnlocked();
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            IsEnabled = false;
            _epoch++;
            ClearUnlocked();
            if (_workers == 0)
            {
                ReleaseEncoderUnlocked();
            }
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
            candidate = Path.Combine(root, UniqueReplayFileName());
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

        if (HasParentDirectorySegment(fullPath) || HasParentDirectorySegment(candidate))
        {
            error = "Replay path must not contain parent-directory segments.";
            return false;
        }

        // Some Windows versions turn a device name into \\.\CON here, so check the name as given.
        if (IsReservedDeviceName(Path.GetFileName(candidate)))
        {
            error = "Replay filename uses a reserved Windows device name.";
            return false;
        }

        var fileName = Path.GetFileName(fullPath);
        if (string.IsNullOrWhiteSpace(fileName)
            || fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            error = "Replay filename contains invalid characters.";
            return false;
        }

        if (IsReservedDeviceName(fileName))
        {
            error = "Replay filename uses a reserved Windows device name.";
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

        error = null;
        return true;
    }

    internal static string UniqueReplayFileName()
        => $"replay-{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}-{Guid.NewGuid().ToString("N")[..8]}.mp4";

    internal static bool IsReservedDeviceName(string fileName)
    {
        // Windows treats CON.tar.mp4 and "CON .mp4" as the device too.
        var stem = fileName.Split('.', 2)[0].TrimEnd(' ');
        return ReservedDeviceNames.Contains(stem);
    }

    internal static bool HasParentDirectorySegment(string path)
    {
        var parts = path.Split(
            [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
            StringSplitOptions.RemoveEmptyEntries);
        return parts.Any(part => part == "..");
    }

    private void TrimUnlocked()
    {
        var maxSeconds = Seconds;
        var drop = 0;
        while (drop < _chunks.Count
               && (_bufferedSeconds > maxSeconds + 1e-9 || _bufferedBytes > MaxBufferedBytes))
        {
            var excess = _bufferedSeconds - maxSeconds;
            if (_hasTimedFrames && _bufferedBytes <= MaxBufferedBytes
                && _chunks[drop].Duration.TotalSeconds - excess >= 0.001)
            {
                // A timed frame can span seconds, so keep the part still inside the window.
                var kept = _chunks[drop];
                _chunks[drop] = kept with { Duration = TimeSpan.FromSeconds(kept.Duration.TotalSeconds - excess) };
                _bufferedSeconds += _chunks[drop].Duration.TotalSeconds - kept.Duration.TotalSeconds;
                break;
            }

            var oldest = _chunks[drop++];
            _bufferedBytes -= oldest.Jpeg.Length;
            _bufferedSeconds -= oldest.Duration.TotalSeconds;
            if (_bufferedBytes < 0) _bufferedBytes = 0;
            if (_bufferedSeconds < 0) _bufferedSeconds = 0;
        }

        if (drop > 0)
        {
            _chunks.RemoveRange(0, drop);
        }
    }

    private void ClearUnlocked()
    {
        _chunks.Clear();
        _bufferedSeconds = 0;
        _bufferedBytes = 0;
        ClearPendingUnlocked();
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Best-effort cleanup after a failed mux.
        }
    }
}
