using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using PulseCast.App.Capture.Camera;

namespace PulseCast.App.Capture.Phone;

/// <summary>
/// Turns JPEG frames from a paired phone browser into a camera source. Frames are decoded
/// only while a capture source is open, and none are kept while privacy is off.
/// </summary>
internal sealed class PhoneCameraFeed
{
    internal const string DeviceId = "pulsecast-browser-phone";
    internal const string DeviceName = "Your phone (browser)";
    internal const int MaxFrameBytes = 2 * 1024 * 1024;
    internal const int MaxEdge = 1920;
    internal const int MaxFramesPerSecond = 15;

    internal enum Result { Accepted, Invalid, Hidden, Restart }

    private readonly object _gate = new();
    private readonly List<Source> _sources = new();
    private bool _hidden;
    private long _epoch;
    private readonly PhoneAvSync _sync = new();
    private Func<long>? _clock;
    private PrivacyGate? _audioPrivacy;

    public bool IsHidden
    {
        get { lock (_gate) { return _hidden; } }
    }

    /// <summary>Changes on every Hide. Frames must carry the value seen when the user started the camera.</summary>
    public long Epoch
    {
        get { lock (_gate) { return _epoch; } }
    }

    /// <summary>Whether the PC has muted the phone microphone.</summary>
    internal Func<bool>? IsMicrophoneMuted { get; init; }

    public bool IsInUse
    {
        get { lock (_gate) { return _sources.Count > 0; } }
    }

    public static CameraDeviceInfo Describe(int width, int height) => new(
        DeviceId,
        DeviceName,
        CameraDeviceKind.Phone,
        IsUvcClassCompliant: false,
        new[] { new CameraCaptureMode(width, height, MaxFramesPerSecond, "MJPG") },
        $"Sent from the phone's browser over Wi-Fi, up to {MaxFramesPerSecond} fps, with sound when the phone allows its microphone.");

    public void Hide()
    {
        lock (_gate)
        {
            _hidden = true;
            _epoch++;
            _sync.Clear();
            foreach (var source in _sources)
            {
                source.Flush();
            }
        }
    }

    public void Resume()
    {
        lock (_gate) { _hidden = false; }
    }

    /// <summary>Connects phone audio to a running mix clock. Without one, audio is discarded.</summary>
    public void AttachAudio(Func<long> clock, PrivacyGate privacy)
    {
        lock (_gate)
        {
            ReleaseHeld(long.MaxValue);
            _sync.Clear();
            _clock = clock;
            _audioPrivacy = privacy;
        }
    }

    public void DetachAudio(PrivacyGate privacy)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(_audioPrivacy, privacy))
            {
                return;
            }

            ReleaseHeld(long.MaxValue);
            _sync.Clear();
            _clock = null;
            _audioPrivacy = null;
        }
    }

    /// <summary>Mono s16 PCM captured at <paramref name="captured"/> on the phone's clock.</summary>
    public Result AcceptAudio(byte[] pcm, int rate, long captured, long startedAt)
    {
        lock (_gate)
        {
            if (_hidden)
            {
                return Result.Hidden;
            }

            if (startedAt != _epoch)
            {
                return Result.Restart;
            }

            if (!PhoneAvSync.IsValid(pcm, rate))
            {
                return Result.Invalid;
            }

            // Sound follows the picture: none is kept unless the phone's camera is open.
            if (_clock is not null && _sources.Count > 0 && _audioPrivacy!.TryAdmit())
            {
                _sync.AddAudio(pcm, rate, captured, _clock());
            }

            return Result.Accepted;
        }
    }

    /// <summary>Called on each mix tick to show frames whose turn has come.</summary>
    public void ReleaseDueFrames(long now)
    {
        lock (_gate)
        {
            if (_clock is not null)
            {
                ReleaseHeld(now);
            }
        }
    }

    public bool ReadAudio(long at, Span<byte> stereo)
    {
        lock (_gate)
        {
            return !_hidden && _clock is not null && _sources.Count > 0 && _sync.Read(at, stereo);
        }
    }

    public void ClearAudio()
    {
        lock (_gate)
        {
            ReleaseHeld(long.MaxValue);
            _sync.Clear();
        }
    }

    private void ReleaseHeld(long now)
    {
        foreach (var source in _sources)
        {
            source.Release(now);
        }
    }

    public Result Accept(byte[] jpeg, long startedAt, out int width, out int height, long? captured = null)    {
        Source[] targets;
        long epoch;
        width = height = 0;
        lock (_gate)
        {
            if (_hidden)
            {
                return Result.Hidden;
            }

            if (startedAt != _epoch)
            {
                return Result.Restart;
            }

            epoch = _epoch;
            targets = _sources.ToArray();
        }

        if (!TryReadJpegSize(jpeg, out width, out height))
        {
            return Result.Invalid;
        }

        foreach (var target in targets)
        {
            var pixels = Decode(jpeg, width, height);
            if (pixels is null)
            {
                return Result.Invalid;
            }

            lock (_gate)
            {
                if (_hidden || epoch != _epoch)
                {
                    return Result.Hidden;
                }

                if (captured is { } time && _clock is not null && _sync.IsActive(_clock()))
                {
                    var now = _clock();
                    target.Hold(_sync.ScheduleVideo(time, now), width, height, pixels);
                    target.Release(now);
                }
                else
                {
                    target.Release(long.MaxValue);
                    target.Deliver(width, height, pixels);
                }
            }
        }

        return Result.Accepted;
    }

    public IVideoCaptureSource Open(CameraCaptureMode mode) => new Source(this, mode);

    /// <summary>Closes open sources so their layers drop the last frame.</summary>
    public void DropSources()
    {
        Source[] targets;
        lock (_gate)
        {
            targets = _sources.ToArray();
            _sources.Clear();
            _sync.Clear();
        }

        foreach (var target in targets)
        {
            target.Lose();
        }
    }

    /// <summary>Reads the size from the JPEG header, so oversized images are refused before decoding.</summary>
    internal static bool TryReadJpegSize(ReadOnlySpan<byte> jpeg, out int width, out int height)
    {
        width = height = 0;
        if (jpeg.Length < 4 || jpeg.Length > MaxFrameBytes || jpeg[0] != 0xFF || jpeg[1] != 0xD8)
        {
            return false;
        }

        var i = 2;
        while (i + 9 < jpeg.Length)
        {
            if (jpeg[i] != 0xFF)
            {
                return false;
            }

            var marker = jpeg[i + 1];
            if (marker == 0xFF)
            {
                i++;
                continue;
            }

            var length = (jpeg[i + 2] << 8) | jpeg[i + 3];
            if (length < 2 || marker is 0xDA or 0xD9)
            {
                return false;
            }

            if (marker is >= 0xC0 and <= 0xCF and not (0xC4 or 0xC8 or 0xCC))
            {
                height = (jpeg[i + 5] << 8) | jpeg[i + 6];
                width = (jpeg[i + 7] << 8) | jpeg[i + 8];
                return width is > 0 and <= MaxEdge && height is > 0 and <= MaxEdge;
            }

            i += 2 + length;
        }

        return false;
    }

    private static byte[]? Decode(byte[] jpeg, int width, int height)
    {
        try
        {
            using var stream = new MemoryStream(jpeg, writable: false);
            using var image = new Bitmap(stream);
            if (image.Width != width || image.Height != height)
            {
                return null;
            }

            var pixels = new byte[width * height * 4];
            var data = image.LockBits(
                new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                if (data.Stride == width * 4)
                {
                    Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
                }
                else
                {
                    for (var y = 0; y < height; y++)
                    {
                        Marshal.Copy(data.Scan0 + y * data.Stride, pixels, y * width * 4, width * 4);
                    }
                }
            }
            finally
            {
                image.UnlockBits(data);
            }

            return pixels;
        }
        catch (Exception ex) when (ex is ArgumentException or ExternalException or OutOfMemoryException
                                       or InvalidOperationException)
        {
            // GDI+ reports undecodable images as any of these.
            return null;
        }
    }

    private sealed class Source(PhoneCameraFeed feed, CameraCaptureMode mode) : IVideoCaptureSource
    {
        private readonly CaptureMonotonicClock _clock = new();
        private BoundedSampleQueue<VideoFrameSample>? _sink;
        private PrivacyGate? _privacy;
        private CopyAccounting? _copies;
        private volatile bool _closed = true;

        public string DisplayName => DeviceName;
        public int Width { get; private set; } = mode.Width;
        public int Height { get; private set; } = mode.Height;
        public int Generation => 1;
        public bool IsClosed => _closed;
        public event Action? SourceClosed;
        public event Action<int, int>? SizeChanged { add { } remove { } }

        public Task StartAsync(
            BoundedSampleQueue<VideoFrameSample> sink,
            PrivacyGate privacy,
            CopyAccounting copies,
            CancellationToken cancellationToken)
        {
            lock (feed._gate)
            {
                _sink = sink;
                _privacy = privacy;
                _copies = copies;
                _closed = false;
                feed._sources.Add(this);
            }

            return Task.CompletedTask;
        }

        public Task StopAsync()
        {
            lock (feed._gate)
            {
                _closed = true;
                _held.Clear();
                feed._sources.Remove(this);
                if (feed._sources.Count == 0) feed._sync.Clear();
            }

            return Task.CompletedTask;
        }

        public async ValueTask DisposeAsync() => await StopAsync().ConfigureAwait(false);

        private readonly Queue<(long Due, int Width, int Height, byte[] Pixels)> _held = new();

        public void Hold(long due, int width, int height, byte[] pixels)
        {
            if (_held.Count >= 8)
            {
                _held.Dequeue();
            }

            _held.Enqueue((due, width, height, pixels));
        }

        public void Release(long now)
        {
            while (_held.Count > 0 && _held.Peek().Due <= now)
            {
                var frame = _held.Dequeue();
                Deliver(frame.Width, frame.Height, frame.Pixels);
            }
        }

        public void Flush()
        {
            _held.Clear();
            _sink?.Flush();
        }

        public void Lose()
        {
            lock (feed._gate)
            {
                if (_closed)
                {
                    return;
                }

                _closed = true;
                Flush();
            }

            SourceClosed?.Invoke();
        }

        public void Deliver(int width, int height, byte[] pixels)
        {
            if (_closed || _sink is null || _privacy is null || !_privacy.TryAdmit())
            {
                return;
            }

            Width = width;
            Height = height;
            _copies?.AddCpuFormatConversion(pixels.Length);
            var sample = new VideoFrameSample(width, height, _clock.Timestamp100Ns(), Generation, pixels);
            try
            {
                _sink.TryEnqueue(sample);
            }
            catch (ObjectDisposedException)
            {
                sample.Dispose();
            }
        }
    }
}

/// <summary>Opens the browser phone feed and passes every other camera to the real backend.</summary>
internal sealed class PhoneCameraSourceFactory(ICameraCaptureSourceFactory inner, PhoneCameraFeed feed)
    : ICameraCaptureSourceFactory
{
    public string BackendDescription => inner.BackendDescription;

    public IVideoCaptureSource? TryOpen(CameraDeviceInfo device, CameraCaptureMode mode) =>
        device?.Id == PhoneCameraFeed.DeviceId ? feed.Open(mode) : inner.TryOpen(device!, mode);
}
