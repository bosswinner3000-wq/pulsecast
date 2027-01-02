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
    private int _privacyCover; // 0 = live allowed, 1 = cover

    public bool IsPrivacyCoverVisible => Volatile.Read(ref _privacyCover) != 0;

    private long _coverEpoch;

    /// <summary>Changes each time the cover goes up, so work held across it can be rejected.</summary>
    internal long CoverEpoch => Interlocked.Read(ref _coverEpoch);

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
        if (Interlocked.Exchange(ref _privacyCover, 1) != 0)
        {
            return;
        }

        Interlocked.Increment(ref _coverEpoch);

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
        Interlocked.Exchange(ref _privacyCover, 0);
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
        Interlocked.Exchange(ref _privacyCover, 0);
        lock (_gate)
        {
            _latest = null;
            _width = 0;
            _height = 0;
        }

        Changed?.Invoke();
    }
}
