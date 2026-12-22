namespace PulseCast.App.Capture;

/// <summary>
/// Short add-source list with plain names. Hardware that is not wired yet is an
/// honest stub (camera / phone / card / virtual cam), not a fake live device.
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

    public const string CameraDeferredHonesty =
        "Your camera is deferred — placeholder only until the live device contract lands (3.2).";

    public const string PhoneDeferredHonesty =
        "Your phone is deferred — placeholder only until phone-as-a-source (3.3).";

    public const string CaptureCardDeferredHonesty =
        "Capture card is deferred — placeholder only until UVC device support (3.2).";

    public const string VirtualCameraDeferredHonesty =
        "Virtual camera is deferred — placeholder only until input support (3.2).";

    public static readonly IReadOnlyList<Entry> Entries = new[]
    {
        new Entry(SourceKind.YourScreen, "Your screen", isStub: false, isBaseCapture: true,
            honestyNote: "Live when you pick a display in Settings."),
        new Entry(SourceKind.Window, "Window", isStub: false, isBaseCapture: true,
            honestyNote: "Live when you pick a window in Settings."),
        new Entry(SourceKind.YourCamera, "Your camera", isStub: true, isBaseCapture: false,
            honestyNote: CameraDeferredHonesty),
        new Entry(SourceKind.YourPhone, "Your phone", isStub: true, isBaseCapture: false,
            honestyNote: PhoneDeferredHonesty),
        new Entry(SourceKind.CaptureCard, "Capture card", isStub: true, isBaseCapture: false,
            honestyNote: CaptureCardDeferredHonesty),
        new Entry(SourceKind.VirtualCamera, "Virtual camera", isStub: true, isBaseCapture: false,
            honestyNote: VirtualCameraDeferredHonesty),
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
