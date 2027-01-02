using PulseCast.App.Services;

namespace PulseCast.App.Extensions;

/// <summary>The only extensions PulseCast ships. Nothing is loaded from disk.</summary>
internal static class BuiltInExtensions
{
    internal const string BlackAndWhiteId = "pulsecast.black-and-white";

    public static IReadOnlyList<ExtensionDefinition> All { get; } =
    [
        new(BlackAndWhiteId, ShippedWithThisBuild("Black and white"), () => new BlackAndWhiteFilter()),
    ];

    // Compiled into Core, so it supports the release line it was built with.
    private static ExtensionCompatibility ShippedWithThisBuild(string name)
    {
        var v = CompatibilityPolicy.AppVersion;
        return new ExtensionCompatibility(name, $"{v.Major}.{v.Minor}.0", $"{v.Major}.{v.Minor}.{int.MaxValue}");
    }
}

internal sealed class BlackAndWhiteFilter : IExtensionFilter
{
    public void Apply(Span<byte> bgra, int width, int height)
    {
        for (var i = 0; i + 3 < bgra.Length; i += 4)
        {
            var gray = (byte)((bgra[i] * 29 + bgra[i + 1] * 150 + bgra[i + 2] * 77) >> 8);
            bgra[i] = bgra[i + 1] = bgra[i + 2] = gray;
        }
    }

    public void Clear()
    {
    }
}
