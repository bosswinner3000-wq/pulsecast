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
    public void ClearStoredFrame_DropsPixelsAndKeepsPrivacyCover()
    {
        var slot = new PreviewFrameSlot();
        slot.Publish(SolidBgra(2, 2, 1, 2, 3), 2, 2);
        slot.ClearStoredFrame();
        Assert.False(slot.TryGetLatest(out _, out _, out _));
        Assert.False(slot.IsPrivacyCoverVisible);

        slot.ShowPrivacyCover();
        slot.ClearStoredFrame();
        Assert.True(slot.IsPrivacyCoverVisible);
        slot.Publish(SolidBgra(2, 2, 9, 9, 9), 2, 2);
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

    [Fact]
    public void ShowPrivacyCover_RepeatedCalls_RaiseChangedOnlyOnce()
    {
        var slot = new PreviewFrameSlot();
        var raises = 0;
        slot.Changed += () => raises++;

        slot.ShowPrivacyCover();
        slot.ShowPrivacyCover();
        slot.ShowPrivacyCover();

        Assert.Equal(1, raises);
        Assert.True(slot.IsPrivacyCoverVisible);
        Assert.False(slot.TryGetLatest(out _, out _, out _));

        slot.ClearPrivacyCover();
        var before = raises;
        slot.ShowPrivacyCover();
        slot.ShowPrivacyCover();
        Assert.Equal(before + 1, raises);
    }

    [Fact]
    public void Publish_SameSizeFrames_ReusesStorageAndKeepsLatestPixels()
    {
        var slot = new PreviewFrameSlot();
        var frame = SolidBgra(8, 4, 1, 2, 3);
        slot.Publish(frame, 8, 4);

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 40; i++)
        {
            frame[0] = (byte)i;
            slot.Publish(frame, 8, 4);
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        frame[0] = 200;

        Assert.True(slot.TryGetLatest(out var copy, out var w, out var h));
        Assert.Equal(8, w);
        Assert.Equal(4, h);
        Assert.Equal(39, copy[0]);
        Assert.Equal(2, copy[1]);
        Assert.Equal(3, copy[2]);
        Assert.True(
            allocated < frame.Length,
            $"Publish allocated {allocated} bytes across 40 same-size frames; expected a reused buffer.");
    }

    [Fact]
    public void TryCopyLatest_CopiesIntoCallerBuffer()
    {
        var slot = new PreviewFrameSlot();
        var frame = SolidBgra(2, 2, 4, 5, 6);
        slot.Publish(frame, 2, 2);

        var destination = new byte[2 * 2 * 4];
        Assert.True(slot.TryCopyLatest(destination, out var width, out var height));
        Assert.Equal(2, width);
        Assert.Equal(2, height);
        Assert.Equal(4, destination[0]);
        Assert.Equal(5, destination[1]);
        Assert.Equal(6, destination[2]);

        frame[0] = 1;
        Assert.Equal(4, destination[0]);

        var tooSmall = new byte[3];
        Assert.False(slot.TryCopyLatest(tooSmall, out width, out height));
        Assert.Equal(2, width);
        Assert.Equal(2, height);

        slot.ShowPrivacyCover();
        Assert.False(slot.TryCopyLatest(destination, out width, out height));
        Assert.Equal(0, width);
        Assert.Equal(0, height);
    }
}
