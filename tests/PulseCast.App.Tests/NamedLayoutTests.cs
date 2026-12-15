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
        Assert.Empty(graph.Layers.Where(l => l.Kind == PreviewLayerKind.CameraStub && l.Visible));
        Assert.DoesNotContain("collection", session.StatusLine, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Apply_ScreenAndCamera_ShowsCameraPip_WaitingWithoutHubDevices()
    {
        var graph = new PreviewLayerGraph();
        var session = new LayoutSession(graph);

        session.Apply(NamedLayoutKind.ScreenAndCamera);

        var camera = Assert.Single(graph.Layers.Where(l => l.Kind == PreviewLayerKind.CameraStub));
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

        var camera = Assert.Single(graph.Layers.Where(l => l.Kind == PreviewLayerKind.CameraStub));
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

        var camera = Assert.Single(graph.Layers.Where(l => l.Kind == PreviewLayerKind.CameraStub));
        Assert.Equal("Logitech C920", camera.DisplayName);
        Assert.False(camera.IsDeviceStub);
        Assert.Contains("Logitech C920", session.HonestyNote, StringComparison.Ordinal);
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
}
