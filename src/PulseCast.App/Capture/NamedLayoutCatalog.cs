namespace PulseCast.App.Capture;

/// <summary>Three named layouts — switch without a collection manager.</summary>
public static class NamedLayoutCatalog
{
    public sealed class Entry
    {
        public Entry(LayoutKind kind, string displayName)
        {
            Kind = kind;
            DisplayName = displayName;
        }

        public LayoutKind Kind { get; }
        public string DisplayName { get; }

        public override string ToString() => DisplayName;
    }

    public static readonly IReadOnlyList<Entry> Entries = new[]
    {
        new Entry(LayoutKind.Screen, "Screen"),
        new Entry(LayoutKind.ScreenAndCamera, "Screen and camera"),
        new Entry(LayoutKind.Camera, "Camera")
    };

    public static Entry Get(LayoutKind kind) =>
        Entries.FirstOrDefault(e => e.Kind == kind)
        ?? throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown layout.");
}
