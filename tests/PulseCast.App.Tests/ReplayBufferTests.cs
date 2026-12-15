using PulseCast.App.Services;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Milestone 5.3: Replay buffer — off until enabled.</summary>
public class ReplayBufferTests
{
    [Fact]
    public void Defaults_Off_UntilEnabled()
    {
        var buffer = new ReplayBuffer();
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
        var buffer = new ReplayBuffer();
        buffer.Enable(30);
        Assert.True(buffer.IsEnabled);
        Assert.Equal(30, buffer.Seconds);

        buffer.AdmitSyntheticSeconds(12);
        Assert.Equal(12, buffer.BufferedSeconds);

        Assert.True(buffer.TrySaveReplay(out var path, out var error));
        Assert.Null(error);
        Assert.False(string.IsNullOrWhiteSpace(path));
        Assert.EndsWith(".mp4", path!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Disable_ClearsBuffer_AndBlocksSave()
    {
        var buffer = new ReplayBuffer();
        buffer.Enable(20);
        buffer.AdmitSyntheticSeconds(8);
        buffer.Disable();

        Assert.False(buffer.IsEnabled);
        Assert.Equal(0, buffer.BufferedSeconds);
        Assert.False(buffer.TrySaveReplay(out _, out var error));
        Assert.Contains("off", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void CircularWindow_CapsAtConfiguredSeconds()
    {
        var buffer = new ReplayBuffer();
        buffer.Enable(10);
        buffer.AdmitSyntheticSeconds(25);
        Assert.Equal(10, buffer.BufferedSeconds);
    }

    [Fact]
    public void Honesty_DocumentsSoakGap()
    {
        Assert.Contains("soak", ReplayBuffer.SoakHonesty, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Dev", ReplayBuffer.SoakHonesty, StringComparison.Ordinal);
    }
}
