using PulseCast.App.Capture;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Milestone 3.1: rearrange sources/layers on the big preview (z-order).</summary>
public class PreviewLayerReorderTests
{
    [Fact]
    public void MoveEarlier_RaisesLayerTowardTopOfList()
    {
        var graph = new PreviewLayerGraph();
        var a = graph.AddFromCatalog(PreviewLayerKind.Image);
        var b = graph.AddFromCatalog(PreviewLayerKind.Text);
        var c = graph.AddFromCatalog(PreviewLayerKind.CameraStub);
        Assert.Equal(new[] { a.Id, b.Id, c.Id }, graph.Layers.Select(l => l.Id).ToArray());

        Assert.True(graph.MoveEarlier(c.Id));
        Assert.Equal(new[] { a.Id, c.Id, b.Id }, graph.Layers.Select(l => l.Id).ToArray());
    }

    [Fact]
    public void MoveLater_LowersLayerTowardBottomOfList()
    {
        var graph = new PreviewLayerGraph();
        var a = graph.AddFromCatalog(PreviewLayerKind.Image);
        var b = graph.AddFromCatalog(PreviewLayerKind.Text);
        Assert.True(graph.MoveLater(a.Id));
        Assert.Equal(new[] { b.Id, a.Id }, graph.Layers.Select(l => l.Id).ToArray());
    }

    [Fact]
    public void MoveEarlier_AtTop_IsNoOpFalse()
    {
        var graph = new PreviewLayerGraph();
        var only = graph.AddFromCatalog(PreviewLayerKind.Image);
        Assert.False(graph.MoveEarlier(only.Id));
        Assert.False(graph.MoveLater(only.Id));
    }

    [Fact]
    public void HitTest_PrefersLaterListEntry_AsTopmost()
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
        // Later list entries paint on top; MoveLater(bottom) puts bottom above top.
        Assert.True(graph.MoveLater(bottom.Id));
        Assert.Same(bottom, graph.HitTest(0.25f, 0.25f));
    }
}

