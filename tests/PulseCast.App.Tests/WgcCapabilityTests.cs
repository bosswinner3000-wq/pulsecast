using PulseCast.App.Capture.Wgc;
using Xunit;

namespace PulseCast.App.Tests;

public class WgcCapabilityTests
{
    [Fact]
    public void Describe_ReturnsNonEmptyStatus()
    {
        var description = WgcCapability.Describe();
        Assert.False(string.IsNullOrWhiteSpace(description));
        Assert.Contains("WGC", description, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void IsSupported_DoesNotThrow()
    {
        var _ = WgcCapability.IsSupported();
    }
}
