using System.Text.Json;
using Xunit;

namespace PulseCast.App.Tests;

internal static class PersistedPreferencesAssertions
{
    /// <summary>
    /// Ensures secret stream-key values were not written to pulsecast.json.
    /// Save-key reuse flags may contain "StreamKey" in the property name.
    /// </summary>
    public static void AssertNoPersistedStreamSecrets(string raw)
    {
        using var doc = JsonDocument.Parse(raw);
        var root = doc.RootElement;
        foreach (var name in new[] { "StreamKey", "stream_key", "streamkey", "AlsoStreamKey", "also_stream_key" })
        {
            Assert.False(root.TryGetProperty(name, out _), $"Unexpected secret property '{name}' in pulsecast.json");
        }
    }
}