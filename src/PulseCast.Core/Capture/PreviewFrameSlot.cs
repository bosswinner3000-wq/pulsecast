namespace PulseCast.App.Capture;

/// <summary>
/// Latest composed BGRA frame for the large honest preview. Same canvas the
/// pipe publishes (letterbox/crop/scale), with an immediate Privacy-off cover
/// that rejects stale frames. Extra CPU copy for UI is intentional and honest.
/// </summary>
public sealed class PreviewFrameSlot
{
    private readonly object _gate = new();
    private byte[]? _storage;
    private byte[]? _latest;
    private int _width;
    private int _height;
    // Odd while covered. Each change adds one, so the flag and the epoch move together.
    private long _coverState;

    public bool IsPrivacyCoverVisible => (Volatile.Read(ref _coverState) & 1) != 0;

    /// <summary>Changes each time the cover goes up, so work held across it can be rejected.</summary>
    internal long CoverEpoch => (Volatile.Read(ref _coverState) + 1) / 2;

    private bool SetCover(bool covered)
    {
        var state = Volatile.Read(ref _coverState);
        while (((state & 1) != 0) != covered)
        {
            var seen = Interlocked.CompareExchange(ref _coverState, state + 1, state);
            if (seen == state) return true;
            state = seen;
        }

        return false;
    }

    public event Action? Changed;

    public void Publish(ReadOnlySpan<byte> bgra, int width, int height)
    {
        if (width <= 0 || height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width));
        }

        var expected = checked(width * height * 4);
        if (bgra.Length < expected)
        {
            throw new ArgumentException("BGRA buffer shorter than width*height*4.", nameof(bgra));
        }

        if (IsPrivacyCoverVisible)
        {
            return;
        }

        lock (_gate)
        {
            if (IsPrivacyCoverVisible)
            {
                return;
            }

            if (_storage is null || _storage.Length != expected)
            {
                _storage = new byte[expected];
            }

            bgra.Slice(0, expected).CopyTo(_storage);
            _latest = _storage;
            _width = width;
            _height = height;
        }

        Changed?.Invoke();
    }

    /// <summary>
    /// Copies the latest frame into <paramref name="destination"/>.
    /// When the slot is empty, width and height are 0.
    /// When the destination is too small, returns false and reports the required size.
    /// </summary>
    public bool TryCopyLatest(Span<byte> destination, out int width, out int height)
    {
        lock (_gate)
        {
            if (IsPrivacyCoverVisible || _latest is null)
            {
                width = 0;
                height = 0;
                return false;
            }

            var bytes = _width * _height * 4;
            if (destination.Length < bytes)
            {
                width = _width;
                height = _height;
                return false;
            }

            _latest.AsSpan(0, bytes).CopyTo(destination);
            width = _width;
            height = _height;
            return true;
        }
    }

    public bool TryGetLatest(out byte[] bgra, out int width, out int height)
    {
        lock (_gate)
        {
            if (IsPrivacyCoverVisible || _latest is null)
            {
                bgra = Array.Empty<byte>();
                width = 0;
                height = 0;
                return false;
            }

            bgra = _latest.ToArray();
            width = _width;
            height = _height;
            return true;
        }
    }

    public void ShowPrivacyCover()
    {
        if (!SetCover(true))
        {
            return;
        }

        lock (_gate)
        {
            _latest = null;
            _width = 0;
            _height = 0;
        }

        Changed?.Invoke();
    }

    public void ClearPrivacyCover()
    {
        SetCover(false);
        Changed?.Invoke();
    }

    /// <summary>
    /// Drops the stored frame without changing the privacy-cover flag.
    /// Used when switching preview orientation so a stale canvas cannot flash.
    /// </summary>
    public void ClearStoredFrame()
    {
        lock (_gate)
        {
            _latest = null;
            _width = 0;
            _height = 0;
        }

        Changed?.Invoke();
    }

    public void ResetIdle()
    {
        SetCover(false);
        lock (_gate)
        {
            _latest = null;
            _width = 0;
            _height = 0;
        }

        Changed?.Invoke();
    }
}
