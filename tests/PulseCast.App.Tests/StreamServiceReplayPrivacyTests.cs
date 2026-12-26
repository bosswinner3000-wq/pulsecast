using PulseCast.App.Services;
using Xunit;

namespace PulseCast.App.Tests;

public class StreamServiceReplayPrivacyTests
{
    [Fact]
    public void PrivacyOff_FlushesReplay_SoPrePrivacyFramesCannotBeSaved()
    {
        var service = new StreamService();
        service.Replay.Enable(10);
        service.Replay.AdmitSyntheticSeconds(4);
        Assert.True(service.Replay.BufferedSeconds > 0);

        service.PrivacyOff();

        Assert.Equal(0, service.Replay.BufferedSeconds);
        Assert.Equal(0, service.Replay.BufferedBytes);
        Assert.False(service.Replay.TrySaveReplay(out var path, out var error));
        Assert.Null(path);
        Assert.Contains("empty", error, StringComparison.OrdinalIgnoreCase);
    }
}
