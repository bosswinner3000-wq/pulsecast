using PulseCast.App.Services;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Milestone 5.3: Replay buffer — off until enabled.</summary>
public class ReplayBufferTests
{
    [Fact]
    public void Defaults_Off_UntilEnabled()
    {
        using var buffer = new ReplayBuffer();
        Assert.False(buffer.IsEnabled);
        Assert.False(ReplayBuffer.IsEnabledByDefault);
        Assert.Equal(ReplayBuffer.DefaultSeconds, buffer.Seconds);
        Assert.Equal(0, buffer.BufferedSeconds);
        Assert.False(buffer.TrySaveReplay(out var path, out var error));
        Assert.Null(path);
        Assert.Contains("off", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Enable_AllowsSave_WhenBufferHasContent()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pulsecast-replay-" + Guid.NewGuid().ToString("N"));
        using var buffer = new ReplayBuffer { SaveDirectoryOverride = dir };
        buffer.Enable(30);
        Assert.True(buffer.IsEnabled);
        Assert.Equal(30, buffer.Seconds);

        buffer.AdmitSyntheticSeconds(12);
        Assert.Equal(12, buffer.BufferedSeconds);
        Assert.True(buffer.BufferedBytes > 0);

        Assert.True(buffer.TrySaveReplay(out var path, out var error));
        Assert.Null(error);
        Assert.False(string.IsNullOrWhiteSpace(path));
        Assert.EndsWith(".mp4", path!, StringComparison.OrdinalIgnoreCase);
        Assert.True(File.Exists(path));
        Assert.True(new FileInfo(path!).Length > 0);
        try { Directory.Delete(dir, recursive: true); } catch { /* temp cleanup */ }
    }

    [Fact]
    public void Disable_ClearsBuffer_AndBlocksSave()
    {
        using var buffer = new ReplayBuffer();
        buffer.Enable(20);
        buffer.AdmitSyntheticSeconds(8);
        buffer.Disable();

        Assert.False(buffer.IsEnabled);
        Assert.Equal(0, buffer.BufferedSeconds);
        Assert.Equal(0, buffer.BufferedBytes);
        Assert.False(buffer.TrySaveReplay(out _, out var error));
        Assert.Contains("off", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void CircularWindow_CapsAtConfiguredSeconds()
    {
        using var buffer = new ReplayBuffer();
        buffer.Enable(10);
        buffer.AdmitSyntheticSeconds(25);
        Assert.Equal(10, buffer.BufferedSeconds);
        Assert.True(buffer.BufferedBytes <= ReplayBuffer.MaxBufferedBytes);
    }

    [Fact]
    public void Flush_AndDispose_ClearBufferedBytes()
    {
        var buffer = new ReplayBuffer();
        buffer.Enable(15);
        buffer.AdmitSyntheticSeconds(6);
        Assert.True(buffer.BufferedBytes > 0);

        buffer.Flush();
        Assert.Equal(0, buffer.BufferedSeconds);
        Assert.Equal(0, buffer.BufferedBytes);
        Assert.True(buffer.IsEnabled);

        buffer.AdmitSyntheticSeconds(3);
        buffer.Dispose();
        Assert.False(buffer.IsEnabled);
        Assert.Equal(0, buffer.BufferedBytes);
        Assert.False(buffer.TrySaveReplay(out _, out var error));
        Assert.Contains("disposed", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SavePath_RejectsTraversalAndInvalidChars()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pulsecast-replay-" + Guid.NewGuid().ToString("N"));
        using var buffer = new ReplayBuffer { SaveDirectoryOverride = dir };
        buffer.Enable(10);
        buffer.AdmitSyntheticSeconds(2);

        Assert.False(buffer.TryResolveSavePath("../escape.mp4", out _, out var traversalError));
        Assert.Contains("folder", traversalError, StringComparison.OrdinalIgnoreCase);

        Assert.False(buffer.TryResolveSavePath("bad|name.mp4", out _, out var invalidError));
        Assert.False(string.IsNullOrWhiteSpace(invalidError));

        Assert.True(buffer.TryResolveSavePath("safe-replay.mp4", out var ok, out var okError));
        Assert.Null(okError);
        Assert.StartsWith(Path.GetFullPath(dir), ok, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Honesty_DocumentsSoakGap()
    {
        Assert.Contains("soak", ReplayBuffer.SoakHonesty, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("not claimed proven green", ReplayBuffer.SoakHonesty, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("PulseCast Dev", ReplayBuffer.SoakHonesty, StringComparison.Ordinal);
    }
}
