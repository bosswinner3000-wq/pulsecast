using PulseCast.App.Capture;
using PulseCast.App.Capture.Camera;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Milestone 3.1/3.2: few named layouts; cameras bind when hub has devices.</summary>
public class NamedLayoutTests
{
    [Fact]
    public void Catalog_HasThreeNamedLayouts_NoCollectionManagerWording()
    {
        var names = NamedLayoutCatalog.Entries.Select(e => e.DisplayName).ToArray();
        Assert.Equal(3, names.Length);
        Assert.Equal(new[] { "Screen", "Screen and camera", "Camera" }, names);
        Assert.DoesNotContain(names, n => n.Contains("collection", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(names, n => n.Contains("scene", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Apply_Screen_ClearsCameraOverlay_KeepsPreviewHonest()
    {
        var graph = new PreviewLayerGraph();
        graph.AddFromCatalog(PreviewLayerKind.CameraStub);
        var session = new LayoutSession(graph);

        session.Apply(NamedLayoutKind.Screen);

        Assert.Equal(NamedLayoutKind.Screen, session.Current);
        Assert.Equal("Screen", session.CurrentDisplayName);
        Assert.DoesNotContain(graph.Layers, l => l.Kind == PreviewLayerKind.CameraStub && l.Visible);
        Assert.DoesNotContain("collection", session.StatusLine, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Apply_ScreenAndCamera_ShowsCameraPip_WaitingWithoutHubDevices()
    {
        var graph = new PreviewLayerGraph();
        var session = new LayoutSession(graph);

        session.Apply(NamedLayoutKind.ScreenAndCamera);

        var camera = Assert.Single(graph.Layers, l => l.Kind == PreviewLayerKind.CameraStub);
        Assert.True(camera.Visible);
        Assert.True(camera.Width < 0.5f);
        Assert.True(camera.Height < 0.5f);
        Assert.True(camera.IsDeviceStub);
        Assert.Contains("plug in", session.HonestyNote, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Apply_Camera_MakesCameraDominant_WithWaitingHonestyWhenEmpty()
    {
        var graph = new PreviewLayerGraph();
        var session = new LayoutSession(graph);

        session.Apply(NamedLayoutKind.Camera);

        var camera = Assert.Single(graph.Layers, l => l.Kind == PreviewLayerKind.CameraStub);
        Assert.True(camera.Visible);
        Assert.True(camera.Width >= 0.9f);
        Assert.True(camera.Height >= 0.9f);
        Assert.Contains("plug in", session.HonestyNote, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Apply_ScreenAndCamera_BindsDemoWebcam_WhenHubProvided()
    {
        var graph = new PreviewLayerGraph();
        using var hub = CameraDeviceServices.CreateSimulatedDemoHub();
        var session = new LayoutSession(graph, hub);

        session.Apply(NamedLayoutKind.ScreenAndCamera);

        var camera = Assert.Single(graph.Layers, l => l.Kind == PreviewLayerKind.CameraStub);
        Assert.Equal("Logitech C920", camera.DisplayName);
        Assert.True(camera.IsBoundToDevice);
        Assert.True(camera.IsDeviceStub);
        Assert.Contains("Logitech C920", session.HonestyNote, StringComparison.Ordinal);
        Assert.Contains("placeholder", session.HonestyNote, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SwitchLayouts_DoesNotRequireCollectionManager_AndPreservesNonCameraOverlays()
    {
        var graph = new PreviewLayerGraph();
        var text = graph.AddFromCatalog(PreviewLayerKind.Text);
        var session = new LayoutSession(graph);

        session.Apply(NamedLayoutKind.ScreenAndCamera);
        session.Apply(NamedLayoutKind.Screen);
        session.Apply(NamedLayoutKind.Camera);

        Assert.Contains(graph.Layers, l => l.Id == text.Id);
        Assert.Equal(NamedLayoutKind.Camera, session.Current);
    }

    [Fact]
    public void Apply_Screen_HidesPhoneAndCardStubs_KeepsImageAndText()
    {
        var graph = new PreviewLayerGraph();
        var phone = graph.AddFromSource(SourceKind.YourPhone);
        var card = graph.AddFromSource(SourceKind.CaptureCard);
        var image = graph.AddFromCatalog(PreviewLayerKind.Image);
        var session = new LayoutSession(graph);

        session.Apply(NamedLayoutKind.Screen);

        Assert.False(phone.Visible);
        Assert.False(card.Visible);
        Assert.True(image.Visible);
        Assert.Contains("No collection manager", session.HonestyNote, StringComparison.Ordinal);
    }

    [Fact]
    public void Apply_UnknownLayout_Throws()
    {
        var session = new LayoutSession(new PreviewLayerGraph());
        Assert.Throws<ArgumentOutOfRangeException>(() => session.Apply((NamedLayoutKind)99));
        Assert.Equal(NamedLayoutKind.Screen, session.Current);
    }

    [Fact]
    public void SnapshotVisiblePaint_CopiesGeometryUsedByLayoutSwitch()
    {
        var graph = new PreviewLayerGraph();
        var session = new LayoutSession(graph);
        session.Apply(NamedLayoutKind.ScreenAndCamera);
        var pip = Assert.Single(graph.SnapshotVisiblePaint());
        Assert.True(pip.Width < 0.5f);

        session.Apply(NamedLayoutKind.Camera);
        var full = Assert.Single(graph.SnapshotVisiblePaint());
        Assert.True(full.Width >= 0.9f);
        Assert.Equal(pip.Layer.Id, full.Layer.Id);
    }

    [Fact]
    public void SwitchLayouts_PreservesUserAdjustedCameraPlacementPerLayout()
    {
        var graph = new PreviewLayerGraph();
        var session = new LayoutSession(graph);

        session.Apply(NamedLayoutKind.ScreenAndCamera);
        var camera = Assert.Single(graph.Layers, l => l.Kind == PreviewLayerKind.CameraStub);
        graph.SetGeometry(camera.Id, 0.12f, 0.18f, 0.22f, 0.24f);

        session.Apply(NamedLayoutKind.Camera);
        Assert.True(camera.Width >= 0.9f);
        graph.SetGeometry(camera.Id, 0.05f, 0.06f, 0.80f, 0.70f);

        session.Apply(NamedLayoutKind.Screen);
        Assert.False(camera.Visible);

        session.Apply(NamedLayoutKind.ScreenAndCamera);
        Assert.True(camera.Visible);
        Assert.Equal(0.12f, camera.X, 3);
        Assert.Equal(0.18f, camera.Y, 3);
        Assert.Equal(0.22f, camera.Width, 3);
        Assert.Equal(0.24f, camera.Height, 3);

        session.Apply(NamedLayoutKind.Camera);
        Assert.Equal(0.05f, camera.X, 3);
        Assert.Equal(0.06f, camera.Y, 3);
        Assert.Equal(0.80f, camera.Width, 3);
        Assert.Equal(0.70f, camera.Height, 3);
    }

    [Fact]
    public void Apply_Screen_RestoresAutoHiddenDeviceStubs_KeepsUserHiddenOnesHidden()
    {
        var graph = new PreviewLayerGraph();
        var phone = graph.AddFromSource(SourceKind.YourPhone);
        var card = graph.AddFromSource(SourceKind.CaptureCard);
        var virt = graph.AddFromSource(SourceKind.VirtualCamera);
        graph.SetVisible(card.Id, false);
        var session = new LayoutSession(graph);

        session.Apply(NamedLayoutKind.ScreenAndCamera);
        Assert.True(phone.Visible);
        Assert.False(card.Visible);
        Assert.True(virt.Visible);

        session.Apply(NamedLayoutKind.Screen);
        Assert.False(phone.Visible);
        Assert.False(card.Visible);
        Assert.False(virt.Visible);

        session.Apply(NamedLayoutKind.ScreenAndCamera);
        Assert.True(phone.Visible);
        Assert.False(card.Visible);
        Assert.True(virt.Visible);
    }

    [Fact]
    public void ScreenLayout_BecomesCustom_WhenDeviceStubIsAddedOrUnhidden()
    {
        var graph = new PreviewLayerGraph();
        var session = new LayoutSession(graph);
        session.Apply(NamedLayoutKind.Screen);
        Assert.Equal("Layout: Screen", session.StatusLine);
        Assert.Contains("your screen", session.HonestyNote, StringComparison.OrdinalIgnoreCase);

        var phone = graph.AddFromSource(SourceKind.YourPhone);
        Assert.True(phone.Visible);
        Assert.Equal(NamedLayoutKind.Screen, session.Current);
        Assert.Equal("Layout: Custom", session.StatusLine);
        Assert.Contains("device placeholder is visible", session.HonestyNote, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("the big preview is your screen", session.HonestyNote, StringComparison.OrdinalIgnoreCase);

        graph.SetVisible(phone.Id, false);
        Assert.Equal("Layout: Screen", session.StatusLine);
        Assert.Contains("your screen", session.HonestyNote, StringComparison.OrdinalIgnoreCase);

        graph.SetVisible(phone.Id, true);
        Assert.Equal("Layout: Custom", session.StatusLine);
        Assert.Contains("Custom", session.HonestyNote, StringComparison.OrdinalIgnoreCase);
    }
}
