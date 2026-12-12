namespace PulseCast.App.Capture;

/// <summary>
/// Latest composed BGRA frame for the large honest preview. Same canvas the
/// pipe publishes (letterbox/crop/scale), with an immediate Privacy-off cover
/// that rejects stale frames. Extra CPU copy for UI is intentional and honest.
/// </summary>
public sealed class PreviewFrameSlot
{
    private readonly object _gate = new();
    private byte[]? _latest;
    private int _width;
    private int _height;
    private int _privacyCover; // 0 = live allowed, 1 = cover

    public bool IsPrivacyCoverVisible => Volatile.Read(ref _privacyCover) != 0;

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

        var copy = bgra.Slice(0, expected).ToArray();
        lock (_gate)
        {
            if (IsPrivacyCoverVisible)
            {
                return;
            }

            _latest = copy;
            _width = width;
            _height = height;
        }

        Changed?.Invoke();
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
        Interlocked.Exchange(ref _privacyCover, 1);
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
