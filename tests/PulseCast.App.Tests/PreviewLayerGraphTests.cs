using PulseCast.App.Capture;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Milestone 2.2: short layer graph — add/hide/move/resize without Studio Mode.</summary>
public class PreviewLayerGraphTests
{
    [Fact]
    public void Catalog_IsShortPlainNames_NoStudioMode()
    {
        var names = PreviewLayerGraph.Catalog.Select(c => c.DisplayName).ToArray();
        Assert.Equal(3, names.Length);
        Assert.Contains(names, n => n.Contains("camera", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(names, n => n.Contains("image", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(names, n => n.Contains("text", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(names, n => n.Contains("studio", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(names, n => n.Contains("collection", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void AddFromCatalog_CameraIsStubPlaceholder_WithDefaultPiPRect()
    {
        var graph = new PreviewLayerGraph();
        var layer = graph.AddFromCatalog(PreviewLayerKind.CameraStub);

        Assert.Equal(PreviewLayerKind.CameraStub, layer.Kind);
        Assert.True(layer.IsCameraStub);
        Assert.Contains("deferred", layer.HonestyNote, StringComparison.OrdinalIgnoreCase);
        Assert.True(layer.Visible);
        Assert.InRange(layer.X, 0f, 1f);
        Assert.InRange(layer.Y, 0f, 1f);
        Assert.True(layer.Width > 0.05f && layer.Width < 0.5f);
        Assert.True(layer.Height > 0.05f && layer.Height < 0.5f);
        Assert.Equal(1f, layer.Opacity);
        Assert.Single(graph.Layers);
        Assert.Same(layer, graph.Selected);
    }

    [Fact]
    public void AddImageAndText_KeepsListShort_AndSelectsNewest()
    {
        var graph = new PreviewLayerGraph();
        graph.AddFromCatalog(PreviewLayerKind.CameraStub);
        var image = graph.AddFromCatalog(PreviewLayerKind.Image);
        var text = graph.AddFromCatalog(PreviewLayerKind.Text);

        Assert.Equal(3, graph.Layers.Count);
        Assert.Same(text, graph.Selected);
        Assert.Equal(PreviewLayerKind.Image, image.Kind);
        Assert.False(string.IsNullOrWhiteSpace(text.TextContent));
    }

    [Fact]
    public void MoveResizeHide_ClampNormalizedRect_AndToggleVisible()
    {
        var graph = new PreviewLayerGraph();
        var layer = graph.AddFromCatalog(PreviewLayerKind.CameraStub);

        graph.MoveLayer(layer.Id, 0.92f, 0.92f);
        Assert.True(layer.X + layer.Width <= 1.0001f);
        Assert.True(layer.Y + layer.Height <= 1.0001f);

        graph.ResizeLayer(layer.Id, 0.01f, 0.01f);
        Assert.True(layer.Width >= PreviewLayer.MinNormalizedSize);
        Assert.True(layer.Height >= PreviewLayer.MinNormalizedSize);

        graph.SetVisible(layer.Id, false);
        Assert.False(layer.Visible);
    }

    [Fact]
    public void Inspector_SetOpacityAndCrop_Clamps()
    {
        var graph = new PreviewLayerGraph();
        var layer = graph.AddFromCatalog(PreviewLayerKind.Image);

        graph.SetOpacity(layer.Id, 1.5f);
        Assert.Equal(1f, layer.Opacity);
        graph.SetOpacity(layer.Id, -0.2f);
        Assert.Equal(0f, layer.Opacity);

        graph.SetCrop(layer.Id, 0.2f, 0.1f, 0.3f, 0.15f);
        Assert.Equal(0.2f, layer.CropLeft);
        Assert.Equal(0.1f, layer.CropTop);
        Assert.Equal(0.3f, layer.CropRight);
        Assert.Equal(0.15f, layer.CropBottom);

        graph.SetCrop(layer.Id, 0.6f, 0.6f, 0.6f, 0.6f);
        Assert.True(layer.CropLeft + layer.CropRight < 1f);
        Assert.True(layer.CropTop + layer.CropBottom < 1f);
    }

    [Fact]
    public void HitTest_PrefersTopmostVisibleLayer()
    {
        var graph = new PreviewLayerGraph();
        var bottom = graph.AddFromCatalog(PreviewLayerKind.Image);
        bottom.X = 0.1f;
        bottom.Y = 0.1f;
        bottom.Width = 0.5f;
        bottom.Height = 0.5f;
        var top = graph.AddFromCatalog(PreviewLayerKind.Text);
        top.X = 0.2f;
        top.Y = 0.2f;
        top.Width = 0.3f;
        top.Height = 0.3f;

        Assert.Same(top, graph.HitTest(0.25f, 0.25f));
        graph.SetVisible(top.Id, false);
        Assert.Same(bottom, graph.HitTest(0.25f, 0.25f));
        Assert.Null(graph.HitTest(0.01f, 0.01f));
    }

    [Fact]
    public void AddImage_SeedsBuiltInSolidSample()
    {
        var graph = new PreviewLayerGraph();
        var image = graph.AddFromCatalog(PreviewLayerKind.Image);
        Assert.True(image.TryGetSource(out var bgra, out var w, out var h));
        Assert.Equal(16, w);
        Assert.Equal(16, h);
        Assert.Equal(32, bgra[0]);
        Assert.Equal(140, bgra[1]);
        Assert.Equal(210, bgra[2]);
    }

    [Fact]
    public void Remove_SelectsLastRemaining_AndUnknownIdsAreNoOps()
    {
        var graph = new PreviewLayerGraph();
        var first = graph.AddFromCatalog(PreviewLayerKind.CameraStub);
        var second = graph.AddFromCatalog(PreviewLayerKind.Image);
        var third = graph.AddFromCatalog(PreviewLayerKind.Text);

        Assert.False(graph.Remove("missing"));
        Assert.False(graph.Select("missing"));
        graph.MoveLayer("missing", 0.1f, 0.1f);
        graph.ResizeLayer("missing", 0.2f, 0.2f);
        graph.SetVisible("missing", false);
        graph.SetOpacity("missing", 0.2f);
        graph.SetCrop("missing", 0.1f, 0.1f, 0.1f, 0.1f);
        graph.SetText("missing", "Nope");

        Assert.True(graph.Remove(third.Id));
        Assert.Equal(2, graph.Layers.Count);
        Assert.Same(second, graph.Selected);

        Assert.True(graph.Select(first.Id));
        Assert.Same(first, graph.Selected);
        Assert.True(graph.Remove(first.Id));
        Assert.Same(second, graph.Selected);

        Assert.True(graph.Remove(second.Id));
        Assert.Empty(graph.Layers);
        Assert.Null(graph.Selected);
    }

    [Fact]
    public void SnapshotVisible_ExcludesHidden_AndKeepsAddOrder()
    {
        var graph = new PreviewLayerGraph();
        var camera = graph.AddFromCatalog(PreviewLayerKind.CameraStub);
        var image = graph.AddFromCatalog(PreviewLayerKind.Image);
        var text = graph.AddFromCatalog(PreviewLayerKind.Text);
        graph.SetVisible(image.Id, false);

        var visible = graph.SnapshotVisible();
        Assert.Equal(2, visible.Length);
        Assert.Same(camera, visible[0]);
        Assert.Same(text, visible[1]);
    }

    [Fact]
    public void SetText_BlankBecomesDefault_AndRaisesChanged()
    {
        var graph = new PreviewLayerGraph();
        var text = graph.AddFromCatalog(PreviewLayerKind.Text);
        var changes = 0;
        graph.Changed += () => changes++;

        graph.SetText(text.Id, "  Live now  ");
        Assert.Equal("Live now", text.TextContent);
        graph.SetText(text.Id, "   ");
        Assert.Equal("Text", text.TextContent);
        Assert.True(changes >= 2);
    }

    [Fact]
    public void NotifyMutated_ClampsSelectedLayer()
    {
        var graph = new PreviewLayerGraph();
        var layer = graph.AddFromCatalog(PreviewLayerKind.CameraStub);
        layer.X = 0.95f;
        layer.Y = 0.95f;
        graph.NotifyMutated();
        Assert.True(layer.X + layer.Width <= 1.0001f);
        Assert.True(layer.Y + layer.Height <= 1.0001f);
    }

    [Fact]
    public void ConcurrentAddAndSnapshot_DoesNotThrow()
    {
        var graph = new PreviewLayerGraph();
        Parallel.For(0, 24, i =>
        {
            var kind = (PreviewLayerKind)(i % 3);
            graph.AddFromCatalog(kind);
            _ = graph.SnapshotVisible();
            _ = graph.Layers;
            _ = graph.HitTest(0.5f, 0.5f);
        });

        Assert.Equal(24, graph.Layers.Count);
        Assert.Equal(24, graph.SnapshotVisible().Length);
    }
}
