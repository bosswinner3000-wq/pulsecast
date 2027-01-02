using PulseCast.App.Capture;
using PulseCast.App.Tests.Fakes;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>
/// Fake WGC frames drive the real session + bridge so CI can exercise the
/// portrait canvas without a Dell display.
/// </summary>
public class FakeCaptureVerticalPipelineTests
{
    [Fact(Timeout = 20000)]
    public async Task FakeVideoSource_PublishesPortraitPreview_AndKeepsLandscapePipe()
    {
        await using var video = new FakeVideoCaptureSource(16, 8, 9, 8, 7, interval: TimeSpan.FromMilliseconds(10));
        await using var session = new CaptureSession(video, null, null);
        await session.StartAsync();

        var preview = new PreviewFrameSlot();
        var layers = new PreviewLayerGraph();
        var cam = layers.AddFromCatalog(PreviewLayerKind.CameraStub);
        cam.StubB = 50;
        cam.StubG = 51;
        cam.StubR = 52;
        var vertical = new VerticalCanvas(8, 16) { Enabled = true };
        vertical.SetPlacement(cam.Id, new VerticalLayerPlacement
        {
            X = 0.5f,
            Y = 0.5f,
            Width = 0.5f,
            Height = 0.5f
        });
        var verticalPreview = new PreviewFrameSlot();

        await using var bridge = new CapturePipeBridge(
            session,
            16,
            8,
            frameRate: 30,
            preview: preview,
            layers: layers,
            verticalCanvas: vertical,
            verticalPreview: verticalPreview);
        bridge.BeginAccept();
        using var client = PipeTestIo.Connect(bridge.VideoPipePath);

        var frame = new byte[16 * 8 * 4];
        Assert.Equal(frame.Length, await PipeTestIo.ReadExactAsync(client, frame, TimeSpan.FromSeconds(8)));
        Assert.True(preview.TryGetLatest(out var landscape, out var lw, out var lh));
        Assert.Equal(16, lw);
        Assert.Equal(8, lh);
        Assert.Equal(frame, landscape);

        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < deadline && !verticalPreview.TryGetLatest(out _, out _, out _))
        {
            await Task.Delay(20);
        }

        Assert.True(verticalPreview.TryGetLatest(out var portrait, out var pw, out var ph), "Portrait preview was not published before the wait deadline.");
        Assert.Equal(8, pw);
        Assert.Equal(16, ph);
        var corner = SyntheticFrames.PixelIndex(8, 7, 15);
        Assert.Equal(50, portrait[corner]);
        Assert.Equal(51, portrait[corner + 1]);
        Assert.Equal(52, portrait[corner + 2]);
        Assert.True(video.FramesEmitted >= 1);
        Assert.True(bridge.Compositor.Telemetry.VerticalCanvasFrames >= 1);
    }

    [Fact(Timeout = 20000)]
    public async Task PrivacyOff_CoversLandscapeAndPortrait_ThenResumeRepublishesBoth()
    {
        await using var video = new FakeVideoCaptureSource(8, 4, 4, 5, 6, interval: TimeSpan.FromMilliseconds(10));
        await using var session = new CaptureSession(video, null, null);
        await session.StartAsync();

        var preview = new PreviewFrameSlot();
        var layers = new PreviewLayerGraph();
        var vertical = new VerticalCanvas(4, 8) { Enabled = true };
        var verticalPreview = new PreviewFrameSlot();

        await using var bridge = new CapturePipeBridge(
            session,
            8,
            4,
            frameRate: 30,
            preview: preview,
            layers: layers,
            verticalCanvas: vertical,
            verticalPreview: verticalPreview);
        bridge.BeginAccept();
        using var client = PipeTestIo.Connect(bridge.VideoPipePath);

        var first = new byte[8 * 4 * 4];
        Assert.Equal(first.Length, await PipeTestIo.ReadExactAsync(client, first, TimeSpan.FromSeconds(8)));
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < deadline && !verticalPreview.TryGetLatest(out _, out _, out _))
        {
            await Task.Delay(20);
        }

        Assert.True(verticalPreview.TryGetLatest(out _, out _, out _), "Portrait preview was not published before the wait deadline.");

        session.PrivacyOff();
        preview.ShowPrivacyCover();
        deadline = DateTime.UtcNow.AddSeconds(5);
        var drain = new byte[first.Length];
        while (DateTime.UtcNow < deadline && !verticalPreview.IsPrivacyCoverVisible)
        {
            // Keep the landscape pipe drained so the pump can observe privacy-off
            // and cover the portrait preview instead of blocking on WriteAsync.
            await PipeTestIo.ReadExactAsync(client, drain, TimeSpan.FromMilliseconds(40));
        }

        Assert.True(preview.IsPrivacyCoverVisible);
        Assert.True(verticalPreview.IsPrivacyCoverVisible, "Portrait privacy cover was not applied before the wait deadline.");
        Assert.False(preview.TryGetLatest(out _, out _, out _));
        Assert.False(verticalPreview.TryGetLatest(out _, out _, out _));

        // Resume first: while privacy is off, the pump may cover the preview again.
        session.Privacy.EnableCapture();
        preview.ClearPrivacyCover();
        verticalPreview.ClearPrivacyCover();
        var second = new byte[8 * 4 * 4];
        Assert.Equal(second.Length, await PipeTestIo.ReadExactAsync(client, second, TimeSpan.FromSeconds(8)));
        Assert.Equal(4, second[0]);

        deadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < deadline && !verticalPreview.TryGetLatest(out _, out _, out _))
        {
            await Task.Delay(20);
        }

        Assert.True(preview.TryGetLatest(out var landscape, out _, out _));
        Assert.Equal(second, landscape);
        Assert.True(verticalPreview.TryGetLatest(out var portrait, out var w, out var h), "Portrait preview was not republished before the wait deadline.");
        Assert.Equal(4, w);
        Assert.Equal(8, h);
        Assert.Equal(4 * 8 * 4, portrait.Length);
    }
}
