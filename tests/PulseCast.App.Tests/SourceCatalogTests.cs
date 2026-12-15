using PulseCast.App.Capture;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Milestone 3.1–3.3: short plain source names; camera / card / phone live.</summary>
public class SourceCatalogTests
{
    [Fact]
    public void Catalog_UsesShortPlainNames_NoObsJargon()
    {
        var names = SourceCatalog.Entries.Select(e => e.DisplayName).ToArray();

        Assert.Contains(names, n => n.Equals("Your screen", StringComparison.Ordinal));
        Assert.Contains(names, n => n.Equals("Window", StringComparison.Ordinal));
        Assert.Contains(names, n => n.Equals("Your camera", StringComparison.Ordinal));
        Assert.Contains(names, n => n.Equals("Your phone", StringComparison.Ordinal));
        Assert.Contains(names, n => n.Equals("Capture card", StringComparison.Ordinal));
        Assert.Contains(names, n => n.Equals("Virtual camera", StringComparison.Ordinal));

        Assert.DoesNotContain(names, n => n.Contains("Display Capture", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(names, n => n.Contains("Video Capture Device", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(names, n => n.Contains("scene", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(names, n => n.Contains("collection", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void CameraCardVirtualPhone_AreLive_NotDeferredStubs()
    {
        Assert.False(SourceCatalog.Get(SourceKind.YourCamera).IsStub);
        Assert.Contains("UVC", SourceCatalog.Get(SourceKind.YourCamera).HonestyNote, StringComparison.OrdinalIgnoreCase);

        Assert.False(SourceCatalog.Get(SourceKind.YourPhone).IsStub);
        Assert.Contains("Use my phone", SourceCatalog.Get(SourceKind.YourPhone).HonestyNote, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("deferred", SourceCatalog.Get(SourceKind.YourPhone).HonestyNote, StringComparison.OrdinalIgnoreCase);

        Assert.False(SourceCatalog.Get(SourceKind.CaptureCard).IsStub);
        Assert.Contains("vendor", SourceCatalog.Get(SourceKind.CaptureCard).HonestyNote, StringComparison.OrdinalIgnoreCase);
        Assert.False(SourceCatalog.Get(SourceKind.VirtualCamera).IsStub);
    }

    [Fact]
    public void ScreenAndWindow_AreLiveCapturePaths_NotDeviceStubs()
    {
        Assert.False(SourceCatalog.Get(SourceKind.YourScreen).IsStub);
        Assert.False(SourceCatalog.Get(SourceKind.Window).IsStub);
        Assert.True(SourceCatalog.Get(SourceKind.YourScreen).IsBaseCapture);
        Assert.True(SourceCatalog.Get(SourceKind.Window).IsBaseCapture);
    }

    [Fact]
    public void AddableEntries_ExcludeBaseCapture_KeepListShort()
    {
        var addable = SourceCatalog.Addable.Select(e => e.Kind).ToArray();
        Assert.DoesNotContain(SourceKind.YourScreen, addable);
        Assert.DoesNotContain(SourceKind.Window, addable);
        Assert.Contains(SourceKind.YourCamera, addable);
        Assert.Contains(SourceKind.YourPhone, addable);
        Assert.Contains(SourceKind.CaptureCard, addable);
        Assert.Contains(SourceKind.VirtualCamera, addable);
        Assert.Contains(SourceKind.Image, addable);
        Assert.Contains(SourceKind.Text, addable);
        Assert.True(addable.Length <= 8);
    }
}
