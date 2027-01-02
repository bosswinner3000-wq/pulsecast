using System.Drawing;
using System.Drawing.Imaging;
using PulseCast.App.Capture;
using PulseCast.App.Services;
using PulseCast.App.Tests.Fakes;
using Xunit;

namespace PulseCast.App.Tests;

[Collection("PulseCastConfigFile")]
public class ImageLayerTests : IAsyncLifetime
{
    private readonly string _dir = Directory.CreateTempSubdirectory("pc-images-").FullName;
    private readonly List<StreamService> _services = [];

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (var s in _services) await s.DisposeAsync();
        Directory.Delete(_dir, true);
    }

    /// <summary>Left third opaque red, middle third half-transparent red, right third clear.</summary>
    private string Png(string name = "logo.png")
    {
        var path = Path.Combine(_dir, name);
        using var bmp = new Bitmap(12, 4, PixelFormat.Format32bppArgb);
        for (var y = 0; y < 4; y++)
            for (var x = 0; x < 12; x++)
                bmp.SetPixel(x, y, Color.FromArgb(x < 4 ? 255 : x < 8 ? 128 : 0, 200, 0, 0));
        bmp.Save(path, ImageFormat.Png);
        return path;
    }

    private string Solid(string name, ImageFormat format, int w = 16, int h = 16)
    {
        var path = Path.Combine(_dir, name);
        using var bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(bmp)) g.Clear(Color.FromArgb(0, 0, 255));
        bmp.Save(path, format);
        return path;
    }

    private static PreviewLayer Loaded(PreviewLayer layer)
    {
        Assert.True(layer.ImageLoad.Wait(TimeSpan.FromSeconds(10)));
        return layer;
    }

    [Fact]
    public async Task SlowFile_DoesNotBlock_AndALateResultIsDropped()
    {
        using var gate = new ManualResetEventSlim();
        var slow = Png("slow.png");
        var fast = Png("fast.png");
        var g = new PreviewLayerGraph
        {
            ImageLoader = (path, budget) => { if (path == slow) gate.Wait(TimeSpan.FromSeconds(10)); return LayerImage.Load(path, budget); }
        };
        var layer = g.AddImage(slow);
        Assert.True(layer.IsImageLoading);
        Assert.Equal(slow, layer.ImagePath);
        var late = layer.ImageLoad;

        g.SetImage(layer.Id, fast);
        Loaded(layer);
        gate.Set();
        await late.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(fast, layer.ImagePath);
        Assert.True(layer.HasImage);
    }

    private static PreviewLayer Fill(PreviewLayerGraph g, string path)
    {
        var layer = Loaded(g.AddImage(path));
        g.SetGeometry(layer.Id, 0, 0, 1, 1);
        return layer;
    }

    private static (int B, int G, int R) At(byte[] c, int w, int x, int y)
    {
        var i = (y * w + x) * 4;
        return (c[i], c[i + 1], c[i + 2]);
    }

    [Theory]
    [InlineData("a.png")]
    [InlineData("a.jpg")]
    [InlineData("a.bmp")]
    [InlineData("a.gif")]
    [InlineData("a.tif")]
    public void CommonFormats_Load(string name)
    {
        var format = Path.GetExtension(name) switch
        {
            ".png" => ImageFormat.Png, ".jpg" => ImageFormat.Jpeg, ".bmp" => ImageFormat.Bmp,
            ".gif" => ImageFormat.Gif, _ => ImageFormat.Tiff
        };
        var path = Solid(name, format);
        var g = new PreviewLayerGraph();
        var layer = Fill(g, path);
        Assert.True(layer.HasImage, layer.ImageIssue);
        Assert.Equal(name, layer.DisplayName);
        File.Delete(path); // The file is not held open.

        var canvas = SyntheticFrames.Solid(16, 16, 0, 0, 0);
        LayerOverlayCompositor.Apply(canvas, 16, 16, g);
        var (b, _, r) = At(canvas, 16, 8, 8);
        Assert.InRange(b, 245, 255);
        Assert.InRange(r, 0, 10);
    }

    [Fact]
    public void Png_TransparencyShowsWhatIsBehind()
    {
        var g = new PreviewLayerGraph();
        var layer = Fill(g, Png());
        var canvas = SyntheticFrames.Solid(12, 4, 100, 100, 100);
        LayerOverlayCompositor.Apply(canvas, 12, 4, g);
        Assert.Equal((0, 0, 200), At(canvas, 12, 1, 1));
        var mid = At(canvas, 12, 5, 1);
        Assert.InRange(mid.R, 148, 152);
        Assert.InRange(mid.B, 48, 52);
        Assert.Equal((100, 100, 100), At(canvas, 12, 10, 1));
        Assert.Equal(255, canvas[(10) * 4 + 3]);

        g.SetOpacity(layer.Id, 0.5f);
        canvas = SyntheticFrames.Solid(12, 4, 100, 100, 100);
        LayerOverlayCompositor.Apply(canvas, 12, 4, g);
        Assert.InRange(At(canvas, 12, 1, 1).R, 148, 152);
    }

    [Fact]
    public void Image_MovesResizesAndKeepsItsShape()
    {
        var g = new PreviewLayerGraph();
        var layer = Loaded(g.AddImage(Solid("sq.png", ImageFormat.Png, 64, 64)));
        Assert.Equal(16f / 9f, layer.Height / layer.Width, 2);

        g.SetGeometry(layer.Id, 0.5f, 0.5f, 0.25f, 0.25f);
        var canvas = SyntheticFrames.Solid(32, 32, 0, 0, 0);
        LayerOverlayCompositor.Apply(canvas, 32, 32, g);
        Assert.Equal((255, 0, 0), At(canvas, 32, 20, 20));
        Assert.Equal((0, 0, 0), At(canvas, 32, 26, 20));

        g.ResizeLayer(layer.Id, 0.5f, 0.5f);
        LayerOverlayCompositor.Apply(canvas, 32, 32, g);
        Assert.Equal((255, 0, 0), At(canvas, 32, 26, 20));

        var vertical = new VerticalCanvas(20, 40);
        vertical.SetPlacement(layer.Id, new VerticalLayerPlacement { X = 0, Y = 0, Width = 1, Height = 1 });
        var portrait = SyntheticFrames.Solid(20, 40, 0, 0, 0);
        LayerOverlayCompositor.ApplyWithPlacements(portrait, 20, 40, g, vertical);
        Assert.Equal((255, 0, 0), At(portrait, 20, 10, 20));
        Assert.Equal((0, 0, 0), At(portrait, 20, 10, 5));
    }

    [Fact]
    public void LargeImage_IsShrunkAtLoad()
    {
        var image = LayerImage.Load(Solid("big.png", ImageFormat.Png, 4000, 2000));
        Assert.InRange(image.Picture!.Pixels, 1, LayerImage.MaxStoredPixels);
        Assert.Equal(LayerImage.LimitIssue, LayerImage.Load(Png(), budget: 10).Issue);
    }

    [Fact]
    public void BadFiles_DrawNothingAndLeaveOtherLayers()
    {
        var junk = Path.Combine(_dir, "junk.png");
        File.WriteAllText(junk, "this is not a picture");
        var empty = Path.Combine(_dir, "empty.png");
        File.WriteAllBytes(empty, []);
        var cut = Path.Combine(_dir, "cut.png");
        File.WriteAllBytes(cut, File.ReadAllBytes(Png())[..20]);

        var g = new PreviewLayerGraph();
        Fill(g, Solid("under.png", ImageFormat.Png));
        var expected = SyntheticFrames.Solid(16, 16, 0, 0, 0);
        LayerOverlayCompositor.Apply(expected, 16, 16, g);

        foreach (var (path, issue) in new[]
        {
            (Path.Combine(_dir, "gone.png"), LayerImage.MissingIssue),
            (Path.Combine(_dir, "nope", "gone.png"), LayerImage.MissingIssue),
            (junk, LayerImage.UnreadableIssue), (empty, LayerImage.UnreadableIssue), (cut, LayerImage.UnreadableIssue),
            ("relative.png", LayerImage.UnreadableIssue), ("https://example.com/a.png", LayerImage.UnreadableIssue),
            (@"\\.\pipe\x", LayerImage.UnreadableIssue), ("C:\\bad|name\0.png", LayerImage.UnreadableIssue)
        })
        {
            var layer = Fill(g, path);
            Assert.False(layer.HasImage);
            Assert.Equal(issue, layer.ImageIssue);
            Assert.Equal(issue, layer.HonestyNote);
        }

        var canvas = SyntheticFrames.Solid(16, 16, 0, 0, 0);
        LayerOverlayCompositor.Apply(canvas, 16, 16, g);
        Assert.Equal(expected, canvas);

        var last = g.Layers[^1];
        g.SetImage(last.Id, Png()); Loaded(last);
        Assert.True(last.HasImage);
        Assert.Null(last.ImageIssue);
    }

    private (StreamService Service, SavedLayouts Store, string? Notice) Launch(params string[] secrets)
    {
        var service = new StreamService(_ => throw new InvalidOperationException("No FFmpeg in this test."));
        _services.Add(service);
        var store = new SavedLayouts(service, new CameraLayoutController(service), Path.Combine(_dir, "layouts.json"),
            () => secrets, TimeSpan.FromMinutes(5));
        var notice = store.Load();
        foreach (var l in service.Layers.Layers) Loaded(l);
        return (service, store, notice);
    }

    [Fact]
    public void SavedLayout_RestoresImages_EvenWhenOneIsMissing()
    {
        var kept = Png("kept.png");
        var lost = Png("lost.png");
        var first = Launch();
        var g = first.Service.Layers;
        var a = g.AddImage(kept);
        g.SetGeometry(a.Id, 0.2f, 0.3f, 0.4f, 0.25f);
        g.SetOpacity(a.Id, 0.6f);
        g.SetCrop(a.Id, 0.1f, 0, 0, 0);
        g.AddImage(lost);
        g.AddFromCatalog(PreviewLayerKind.Image);
        first.Store.Dispose();
        File.Delete(lost);

        var second = Launch();
        Assert.Null(second.Notice);
        var layers = second.Service.Layers.Layers;
        Assert.Equal(3, layers.Count);
        Assert.True(layers[0].HasImage);
        Assert.Equal((kept, "kept.png", 0.2f, 0.3f, 0.4f, 0.25f, 0.6f, 0.1f),
            (layers[0].ImagePath, layers[0].DisplayName, layers[0].X, layers[0].Y, layers[0].Width, layers[0].Height, layers[0].Opacity, layers[0].CropLeft));
        Assert.Equal(LayerImage.MissingIssue, layers[1].ImageIssue);
        Assert.Null(layers[2].ImagePath);
        second.Service.Layers.SetOpacity(layers[1].Id, 0.5f);
        second.Store.Dispose();

        Png("lost.png");
        var third = Launch();
        Assert.True(third.Service.Layers.Layers[1].HasImage);
        third.Store.Dispose();
    }

    [Fact]
    public void SavedLayout_LeavesOutAPathHoldingAKey()
    {
        var first = Launch("dummy-secret");
        first.Service.Layers.AddImage(Png("dummy-secret.png"));
        first.Store.Dispose();
        Assert.DoesNotContain("dummy-secret", File.ReadAllText(Path.Combine(_dir, "layouts.json")));

        var second = Launch();
        Assert.Equal(LayerImage.NotSavedIssue, second.Service.Layers.Layers[0].ImageIssue);
        second.Store.Dispose();
    }

    [Fact]
    public async Task Image_ReachesPreviewAndOutput_AndPrivacyCoversIt()
    {
        await using var session = new CaptureSession(null, null, null);
        session.Privacy.EnableCapture();
        var preview = new PreviewFrameSlot();
        var g = new PreviewLayerGraph();
        var layer = Fill(g, Png());
        layer.ClearSource(); // Clearing capture frames keeps the picture.

        await using var bridge = new CapturePipeBridge(session, 12, 4, frameRate: 1, preview: preview, layers: g);
        bridge.BeginAccept();
        using var client = PipeTestIo.Connect(bridge.VideoPipePath);
        Assert.True(session.VideoQueue.TryEnqueue(new VideoFrameSample(12, 4, 1, 1, SyntheticFrames.Solid(12, 4, 9, 8, 7))));
        var frame = new byte[12 * 4 * 4];
        Assert.Equal(frame.Length, await PipeTestIo.ReadExactAsync(client, frame, PipeTestIo.DefaultReadTimeout));
        Assert.Equal((0, 0, 200), At(frame, 12, 1, 1));
        Assert.Equal((9, 8, 7), At(frame, 12, 10, 1));
        Assert.True(preview.TryGetLatest(out var slot, out _, out _));
        Assert.Equal(frame, slot);

        session.Privacy.PrivacyOff(session.VideoQueue);
        preview.ShowPrivacyCover();
        await Task.Delay(40);
        Assert.True(preview.IsPrivacyCoverVisible);
        Assert.False(preview.TryGetLatest(out _, out _, out _));

        session.Privacy.EnableCapture();
        preview.ClearPrivacyCover();
        Assert.True(session.VideoQueue.TryEnqueue(new VideoFrameSample(12, 4, 2, 1, SyntheticFrames.Solid(12, 4, 4, 5, 6))));
        Assert.Equal(frame.Length, await PipeTestIo.ReadExactAsync(client, frame, PipeTestIo.DefaultReadTimeout));
        Assert.Equal((0, 0, 200), At(frame, 12, 1, 1));
        Assert.Equal((4, 5, 6), At(frame, 12, 10, 1));
    }
}
