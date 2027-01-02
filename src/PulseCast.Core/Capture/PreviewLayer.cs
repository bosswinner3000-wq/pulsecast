namespace PulseCast.App.Capture;

/// <summary>
/// One overlay on the large preview / encode canvas. Geometry is normalized
/// to the canvas (0–1). Camera / card / virtual cam / phone bind to plain device names (3.2 / 3.3).
/// </summary>
public sealed class PreviewLayer
{
    public const float MinNormalizedSize = 0.05f;
    public const string CameraWaitingHonesty =
        "Waiting for a UVC webcam — plug one in and it appears by plain name.";

    public const string PreviewCaptureInactiveHonesty =
        "preview capture not active yet";

    private readonly object _sourceGate = new();
    private LayerSourceFrame? _source;
    private long _sourceVersion;
    private Camera.CameraFrameBufferPool? _copyPool;
    private string? _captureIssue;

    private PreviewLayer(string id, PreviewLayerKind kind, string displayName)
    {
        Id = id;
        Kind = kind;
        DisplayName = displayName;
    }

    public string Id { get; }
    public PreviewLayerKind Kind { get; }
    public string DisplayName { get; set; }
    public bool Visible { get; set; } = true;

    /// <summary>Raised when the user-facing capture issue changes, including when a real frame clears it.</summary>
    public event Action? CaptureIssueChanged;

    /// <summary>Current capture issue, if the pump recorded one.</summary>
    public string? CaptureIssue
    {
        get
        {
            lock (_sourceGate)
            {
                return _captureIssue;
            }
        }
    }

    public float X { get; set; }
    public float Y { get; set; }
    public float Width { get; set; }
    public float Height { get; set; }

    public float Opacity { get; set; } = 1f;
    public float CropLeft { get; set; }
    public float CropTop { get; set; }
    public float CropRight { get; set; }
    public float CropBottom { get; set; }

    public string TextContent { get; set; } = "Text";
    public string? ImagePath { get; set; }

    private volatile LayerImage? _image;

    /// <summary>The chosen picture file. Kept apart from live frames, so clearing capture never drops it.</summary>
    internal LayerImage? Image => _image;

    /// <summary>Why the chosen picture can't be shown, or null.</summary>
    public string? ImageIssue => _image?.Issue;

    public bool HasImage => _image?.Picture is not null;

    public bool IsImageLoading => _image?.IsLoading == true;

    /// <summary>Completes when the latest background load has been applied or dropped.</summary>
    internal Task ImageLoad { get; set; } = Task.CompletedTask;

    internal LayerPictureCache LandscapePicture { get; } = new();

    internal LayerPictureCache VerticalPicture { get; } = new();

    internal void SetImage(LayerImage image)
    {
        ImagePath = image.Path;
        DisplayName = LayerImage.NameFor(image.Path);
        _image = image;
    }

    internal void DropImageCaches()
    {
        LandscapePicture.Drop();
        VerticalPicture.Drop();
    }

    /// <summary>Bound MF / sim device id when a live camera or card is selected.</summary>
    public string? BoundDeviceId { get; set; }

    /// <summary>Plain mode label the device reported (e.g. 4K · 30 fps), if known.</summary>
    public string? BoundModeLabel { get; set; }

    /// <summary>Exact mode identity used to open capture; independent of the rounded display label.</summary>
    public string? BoundModeKey { get; set; }

    /// <summary>Increments when the bound camera or mode changes so a failed open can retry.</summary>
    public int BindingGeneration { get; private set; }

    internal void NoteBindingChanged() => BindingGeneration++;

    public string BoundVendorHonesty { get; set; } = string.Empty;

    public byte StubB { get; set; } = 48;
    public byte StubG { get; set; } = 96;
    public byte StubR { get; set; } = 180;

    public bool IsCameraStub => Kind == PreviewLayerKind.CameraStub && !HasLiveCapture;

    public bool IsBoundToDevice => !string.IsNullOrWhiteSpace(BoundDeviceId);

    /// <summary>True only after a capture pump has copied a real frame onto this layer.</summary>
    public bool HasLiveCapture
    {
        get
        {
            lock (_sourceGate)
            {
                return _source is not null;
            }
        }
    }

    public bool IsDeviceStub =>
        (Kind is PreviewLayerKind.CameraStub
            or PreviewLayerKind.PhoneStub
            or PreviewLayerKind.CaptureCardStub
            or PreviewLayerKind.VirtualCameraStub)
        && !HasLiveCapture;

    public string HonestyNote
    {
        get
        {
            if (IsBoundToDevice)
            {
                if (!HasLiveCapture)
                {
                    string inactive;
                    lock (_sourceGate)
                    {
                        inactive = string.IsNullOrWhiteSpace(_captureIssue)
                            ? $"{DisplayName} — listed by plain name; {PreviewCaptureInactiveHonesty} (placeholder)."
                            : $"{DisplayName} — {_captureIssue} (placeholder).";
                    }

                    if (!string.IsNullOrWhiteSpace(BoundVendorHonesty))
                    {
                        inactive += " " + BoundVendorHonesty;
                    }

                    return inactive;
                }

                var mode = string.IsNullOrWhiteSpace(BoundModeLabel)
                    ? "modes appear when the device reports them"
                    : BoundModeLabel;
                var note = $"{DisplayName} — {mode}.";
                if (!string.IsNullOrWhiteSpace(BoundVendorHonesty))
                {
                    note += " " + BoundVendorHonesty;
                }

                return note;
            }

            return Kind switch
            {
                PreviewLayerKind.CameraStub => CameraWaitingHonesty,
                PreviewLayerKind.PhoneStub => SourceCatalog.PhoneWaitingHonesty,
                PreviewLayerKind.CaptureCardStub => SourceCatalog.CaptureCardWaitingHonesty,
                PreviewLayerKind.VirtualCameraStub => SourceCatalog.VirtualCameraWaitingHonesty,
                PreviewLayerKind.Image => ImageIssue ?? string.Empty,
                _ => string.Empty
            };
        }
    }

    public static PreviewLayer CreateDefault(PreviewLayerKind kind)
    {
        var id = Guid.NewGuid().ToString("N");
        return kind switch
        {
            PreviewLayerKind.CameraStub => new PreviewLayer(id, kind, "Your camera")
            {
                X = 0.68f,
                Y = 0.62f,
                Width = 0.28f,
                Height = 0.32f,
                StubB = 48,
                StubG = 96,
                StubR = 180
            },
            PreviewLayerKind.PhoneStub => new PreviewLayer(id, kind, "Your phone")
            {
                X = 0.62f,
                Y = 0.12f,
                Width = 0.30f,
                Height = 0.48f,
                StubB = 64,
                StubG = 72,
                StubR = 160
            },
            PreviewLayerKind.CaptureCardStub => new PreviewLayer(id, kind, "Capture card")
            {
                X = 0.10f,
                Y = 0.12f,
                Width = 0.42f,
                Height = 0.36f,
                StubB = 40,
                StubG = 110,
                StubR = 90
            },
            PreviewLayerKind.VirtualCameraStub => new PreviewLayer(id, kind, "Virtual camera")
            {
                X = 0.55f,
                Y = 0.18f,
                Width = 0.34f,
                Height = 0.34f,
                StubB = 90,
                StubG = 70,
                StubR = 140
            },
            PreviewLayerKind.Image => new PreviewLayer(id, kind, "Image")
            {
                X = 0.08f,
                Y = 0.08f,
                Width = 0.28f,
                Height = 0.28f
            },
            PreviewLayerKind.Text => new PreviewLayer(id, kind, "Text")
            {
                X = 0.08f,
                Y = 0.78f,
                Width = 0.36f,
                Height = 0.12f,
                TextContent = "PulseCast"
            },
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
    }

    public void SetSolidSource(int width, int height, byte b, byte g, byte r, byte a = 255)
    {
        if (width <= 0 || height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width));
        }

        var buf = new byte[checked(width * height * 4)];
        for (var i = 0; i < buf.Length; i += 4)
        {
            buf[i] = b;
            buf[i + 1] = g;
            buf[i + 2] = r;
            buf[i + 3] = a;
        }

        SetSourceBgra(buf, width, height);
    }

    public void SetSourceBgra(byte[] bgra, int width, int height)
    {
        if (bgra is null)
        {
            throw new ArgumentNullException(nameof(bgra));
        }

        if (width <= 0 || height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width));
        }

        if (bgra.Length < checked(width * height * 4))
        {
            throw new ArgumentException("BGRA buffer shorter than width*height*4.", nameof(bgra));
        }

        SetSourceBgra(bgra.AsSpan(0, checked(width * height * 4)), width, height);
    }

    /// <summary>Copy a BGRA span onto this layer without an intermediate full-frame clone.</summary>
    public void SetSourceBgra(ReadOnlySpan<byte> bgra, int width, int height)
    {
        if (width <= 0 || height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width));
        }

        var length = checked(width * height * 4);
        if (bgra.Length < length)
        {
            throw new ArgumentException("BGRA buffer shorter than width*height*4.", nameof(bgra));
        }

        Camera.CameraFrameBufferPool pool;
        lock (_sourceGate)
        {
            pool = _copyPool ??= new Camera.CameraFrameBufferPool();
        }

        var copy = pool.Rent(length);
        bgra.Slice(0, length).CopyTo(copy);
        PublishSource(copy, width, height, pool.Return);
    }

    /// <summary>
    /// Takes over a pooled camera frame without copying. The caller may still dispose
    /// <paramref name="sample"/>. Other samples are copied.
    /// </summary>
    internal void TakeSourceFrame(VideoFrameSample sample)
    {
        if (sample.TryDetachPooledBuffer(out var buffer, out var release))
        {
            PublishSource(buffer, sample.Width, sample.Height, release);
            return;
        }

        SetSourceBgra(sample.Bgra, sample.Width, sample.Height);
    }

    private void PublishSource(byte[] buffer, int width, int height, Action<byte[]> release)
    {
        bool notify;
        lock (_sourceGate)
        {
            var becameLive = _source is null;
            _source?.Release();
            _source = new LayerSourceFrame(buffer, width, height, ++_sourceVersion, release);
            var issueChanged = _captureIssue is not null;
            _captureIssue = null;
            notify = becameLive || issueChanged;
        }

        if (notify)
        {
            CaptureIssueChanged?.Invoke();
        }
    }

    public void SetCaptureIssue(string? message)
    {
        var normalized = string.IsNullOrWhiteSpace(message) ? null : message.Trim();
        lock (_sourceGate)
        {
            if (string.Equals(_captureIssue, normalized, StringComparison.Ordinal))
            {
                return;
            }

            _captureIssue = normalized;
        }

        CaptureIssueChanged?.Invoke();
    }

    public void ClearSource()
    {
        lock (_sourceGate)
        {
            _source?.Release();
            _source = null;
            _copyPool = null;
        }

        LandscapeScale.Drop();
        VerticalScale.Drop();
    }

    /// <summary>Each output lane keeps its own scaled copy of this layer.</summary>
    internal LayerScaleCache LandscapeScale { get; } = new();

    internal LayerScaleCache VerticalScale { get; } = new();

    /// <summary>Borrows the current frame without copying. The caller must release it.</summary>
    internal LayerSourceFrame? AcquireSource()
    {
        lock (_sourceGate)
        {
            _source?.Retain();
            return _source;
        }
    }

    public bool TryGetSource(out ReadOnlySpan<byte> bgra, out int width, out int height)
    {
        lock (_sourceGate)
        {
            if (_source is null)
            {
                bgra = default;
                width = 0;
                height = 0;
                return false;
            }

            // The span outlives this lock, so its buffer must never be recycled.
            _source.KeepBuffer();
            bgra = _source.Bgra;
            width = _source.Width;
            height = _source.Height;
            return true;
        }
    }

    /// <summary>Thread-safe snapshot of the current source frame.</summary>
    public bool TryCopySource(out byte[] bgra, out int width, out int height)
    {
        lock (_sourceGate)
        {
            if (_source is null)
            {
                bgra = Array.Empty<byte>();
                width = 0;
                height = 0;
                return false;
            }

            bgra = (byte[])_source.Bgra.Clone();
            width = _source.Width;
            height = _source.Height;
            return true;
        }
    }

    public void ClampGeometry()
    {
        Width = Math.Clamp(Width, MinNormalizedSize, 1f);
        Height = Math.Clamp(Height, MinNormalizedSize, 1f);
        X = Math.Clamp(X, 0f, 1f - Width);
        Y = Math.Clamp(Y, 0f, 1f - Height);
        Opacity = Math.Clamp(Opacity, 0f, 1f);
        ClampCrop();
    }

    public void ClampCrop()
    {
        CropLeft = Math.Clamp(CropLeft, 0f, 0.9f);
        CropTop = Math.Clamp(CropTop, 0f, 0.9f);
        CropRight = Math.Clamp(CropRight, 0f, 0.9f);
        CropBottom = Math.Clamp(CropBottom, 0f, 0.9f);
        if (CropLeft + CropRight >= 0.95f)
        {
            var scale = 0.94f / (CropLeft + CropRight);
            CropLeft *= scale;
            CropRight *= scale;
        }

        if (CropTop + CropBottom >= 0.95f)
        {
            var scale = 0.94f / (CropTop + CropBottom);
            CropTop *= scale;
            CropBottom *= scale;
        }
    }
}
