namespace PulseCast.App.Capture;

/// <summary>
/// Short add-source list with plain names. Camera / capture card / virtual cam
/// use the live UVC device contract (3.2). Phone uses USB / Windows connected / browser pairing (3.3).
/// </summary>
public static class SourceCatalog
{
    public sealed class Entry
    {
        public Entry(
            SourceKind kind,
            string displayName,
            bool isStub,
            bool isBaseCapture,
            string honestyNote)
        {
            Kind = kind;
            DisplayName = displayName;
            IsStub = isStub;
            IsBaseCapture = isBaseCapture;
            HonestyNote = honestyNote;
        }

        public SourceKind Kind { get; }
        public string DisplayName { get; }
        public bool IsStub { get; }
        public bool IsBaseCapture { get; }
        public string HonestyNote { get; }

        public override string ToString() => DisplayName;
    }

    public const string CameraLiveHonesty =
        "Your camera lists UVC webcams by plain name; modes are only what the device reports. "
        + "Preview capture is not active until frames arrive — listed devices stay placeholders until then.";

    public const string PhoneDeferredHonesty =
        "Your phone is deferred — placeholder only until phone-as-a-source (3.3).";

    public const string PhoneLiveHonesty =
        "Use my phone next to Your camera: USB webcam mode when the phone appears as a camera, "
        + "Windows connected camera (Phone Link). "
        + "Wi-Fi browser pairing is not wired yet — no QR code or local listener is running. "
        + "Android webcam mode and Windows connected camera are not guaranteed on every phone; "
        + "iPhone Continuity Camera is Mac-only. "
        + "Preview capture is not active until frames arrive — a listed phone stays a placeholder until then. "
        + "Wi-Fi browser camera ingest stays partial until a trusted local HTTPS soak. "
        + "PulseCast Remote (5.4) is a separate opt-in control page on the same Wi-Fi and can run together with phone-as-camera; "
        + "a native store remote app is a separate product — local network only.";

    public const string PhoneWaitingHonesty =
        "Waiting for Your phone — tap Use my phone after you plug in USB webcam mode "
        + "or link a Windows connected camera. Wi-Fi browser pairing is not wired yet.";

    public const string PhoneBrowserPairingNotWiredHonesty =
        "Wi-Fi browser pairing is not wired yet — PulseCast is not drawing a QR code and is not listening for a phone browser. "
        + "Plug in USB webcam mode or link a Windows connected camera (Phone Link). "
        + "For first-time Phone Link, open Mobile devices in Windows Settings (ms-settings:mobile-devices).";

    public const string CaptureCardLiveHonesty =
        "Capture card lists UVC HDMI dongles by plain name. Vendor-proprietary (non-UVC) cards "
        + "may still need the vendor driver — PulseCast uses them once Windows lists them. "
        + "Preview capture is not active until frames arrive — listed cards stay placeholders until then.";

    public const string VirtualCameraLiveHonesty =
        "Virtual camera inputs appear by plain name when Windows lists them. "
        + "Preview capture is not active until frames arrive — listed virtual cameras stay placeholders until then.";

    public const string CaptureCardWaitingHonesty =
        "Waiting for a UVC capture card — plug one in and it appears by plain name.";

    public const string VirtualCameraWaitingHonesty =
        "Waiting for a virtual camera — it appears by plain name when Windows lists it.";

    public static readonly IReadOnlyList<Entry> Entries = new[]
    {
        new Entry(SourceKind.YourScreen, "Your screen", isStub: false, isBaseCapture: true,
            honestyNote: "Live when you pick a display in Settings."),
        new Entry(SourceKind.Window, "Window", isStub: false, isBaseCapture: true,
            honestyNote: "Live when you pick a window in Settings."),
        new Entry(SourceKind.YourCamera, "Your camera", isStub: false, isBaseCapture: false,
            honestyNote: CameraLiveHonesty),
        new Entry(SourceKind.YourPhone, "Your phone", isStub: false, isBaseCapture: false,
            honestyNote: PhoneLiveHonesty),
        new Entry(SourceKind.CaptureCard, "Capture card", isStub: false, isBaseCapture: false,
            honestyNote: CaptureCardLiveHonesty),
        new Entry(SourceKind.VirtualCamera, "Virtual camera", isStub: false, isBaseCapture: false,
            honestyNote: VirtualCameraLiveHonesty),
        new Entry(SourceKind.Image, "Image", isStub: false, isBaseCapture: false,
            honestyNote: string.Empty),
        new Entry(SourceKind.Text, "Text", isStub: false, isBaseCapture: false,
            honestyNote: string.Empty)
    };

    public static IReadOnlyList<Entry> Addable { get; } = Entries
        .Where(e => !e.IsBaseCapture)
        .ToArray();

    public static Entry Get(SourceKind kind) =>
        Entries.FirstOrDefault(e => e.Kind == kind)
        ?? throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown source kind.");

    public static PreviewLayerKind ToLayerKind(SourceKind kind) =>
        kind switch
        {
            SourceKind.YourCamera => PreviewLayerKind.CameraStub,
            SourceKind.YourPhone => PreviewLayerKind.PhoneStub,
            SourceKind.CaptureCard => PreviewLayerKind.CaptureCardStub,
            SourceKind.VirtualCamera => PreviewLayerKind.VirtualCameraStub,
            SourceKind.Image => PreviewLayerKind.Image,
            SourceKind.Text => PreviewLayerKind.Text,
            _ => throw new ArgumentOutOfRangeException(
                nameof(kind),
                kind,
                "Base capture sources are picked in Settings, not added as overlay layers.")
        };
}
