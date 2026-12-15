namespace PulseCast.App.Capture;

/// <summary>Three named layouts — switch without a collection manager.</summary>
public static class NamedLayoutCatalog
{
    public sealed class Entry
    {
        public Entry(NamedLayoutKind kind, string displayName)
        {
            Kind = kind;
            DisplayName = displayName;
        }

        public NamedLayoutKind Kind { get; }
        public string DisplayName { get; }

        public override string ToString() => DisplayName;
    }

    public static readonly IReadOnlyList<Entry> Entries = new[]
    {
        new Entry(NamedLayoutKind.Screen, "Screen"),
        new Entry(NamedLayoutKind.ScreenAndCamera, "Screen and camera"),
        new Entry(NamedLayoutKind.Camera, "Camera")
    };

    public static Entry Get(NamedLayoutKind kind) =>
        Entries.FirstOrDefault(e => e.Kind == kind)
        ?? throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown layout.");
}
