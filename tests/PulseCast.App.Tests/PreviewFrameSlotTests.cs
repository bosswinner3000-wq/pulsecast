using PulseCast.App.Capture;
using Xunit;

namespace PulseCast.App.Tests;

public class PreviewFrameSlotTests
{
    private static byte[] SolidBgra(int w, int h, byte b, byte g, byte r, byte a = 255)
    {
        var buf = new byte[w * h * 4];
        for (var i = 0; i < buf.Length; i += 4)
        {
            buf[i] = b;
            buf[i + 1] = g;
            buf[i + 2] = r;
            buf[i + 3] = a;
        }

        return buf;
    }

    [Fact]
    public void Publish_StoresComposedFrameSnapshot()
    {
        var slot = new PreviewFrameSlot();
        var frame = SolidBgra(4, 2, 10, 20, 30);

        slot.Publish(frame, 4, 2);

        Assert.True(slot.TryGetLatest(out var copy, out var w, out var h));
        Assert.Equal(4, w);
        Assert.Equal(2, h);
        Assert.Equal(frame, copy);
        Assert.False(slot.IsPrivacyCoverVisible);
    }

    [Fact]
    public void ShowPrivacyCover_ClearsFrameAndBlocksStalePublish()
    {
        var slot = new PreviewFrameSlot();
        slot.Publish(SolidBgra(2, 2, 1, 2, 3), 2, 2);

        slot.ShowPrivacyCover();

        Assert.True(slot.IsPrivacyCoverVisible);
        Assert.False(slot.TryGetLatest(out _, out _, out _));

        // Stale composed frames must not resurrect after Privacy off.
        slot.Publish(SolidBgra(2, 2, 9, 9, 9), 2, 2);
        Assert.True(slot.IsPrivacyCoverVisible);
        Assert.False(slot.TryGetLatest(out _, out _, out _));
    }

    [Fact]
    public void ClearPrivacyCover_AllowsPublishAgain()
    {
        var slot = new PreviewFrameSlot();
        slot.ShowPrivacyCover();
        slot.ClearPrivacyCover();

        slot.Publish(SolidBgra(2, 2, 4, 5, 6), 2, 2);

        Assert.False(slot.IsPrivacyCoverVisible);
        Assert.True(slot.TryGetLatest(out var copy, out var w, out var h));
        Assert.Equal(2, w);
        Assert.Equal(2, h);
        Assert.Equal(4, copy[0]);
    }

    [Fact]
    public void Publish_MatchesLetterboxedCompositorOutput()
    {
        var compositor = new D3D11FrameCompositor(4, 4, CompositionMode.Letterbox);
        var src = SolidBgra(4, 2, 0, 0, 255);
        var composed = compositor.Compose(src, 4, 2);

        var slot = new PreviewFrameSlot();
        slot.Publish(composed, compositor.OutputWidth, compositor.OutputHeight);

        Assert.True(slot.TryGetLatest(out var preview, out var w, out var h));
        Assert.Equal(compositor.OutputWidth, w);
        Assert.Equal(compositor.OutputHeight, h);
        Assert.Equal(composed, preview);
        // Top letterbox bar stays black — same pixels the pipe would see.
        Assert.Equal(0, preview[0]);
        Assert.Equal(0, preview[1]);
        Assert.Equal(0, preview[2]);
    }
}
