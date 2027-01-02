using PulseCast.App.Services;

namespace PulseCast.App.Extensions;

/// <summary>
/// A first-party extension compiled into Core. The compatibility range is checked before
/// <see cref="Create"/> runs, so a refused extension is never constructed.
/// </summary>
internal sealed record ExtensionDefinition(string Id, ExtensionCompatibility Compatibility, Func<IExtension> Create);

/// <summary>
/// Extensions see only BGRA pixels. They get no settings, keys, commands, or remote access,
/// and must not block, open network listeners, or keep pixels after <see cref="Clear"/>.
/// </summary>
internal interface IExtension
{
    /// <summary>Drop any pixels held. Called after privacy off and when the host shuts down.</summary>
    void Clear();
}

/// <summary>Draws a fixed-size picture into a buffer the host owns.</summary>
internal interface IExtensionSource : IExtension
{
    int Width { get; }
    int Height { get; }

    /// <summary>Fills <paramref name="bgra"/>. Returns false when there is no picture.</summary>
    bool TryRender(Span<byte> bgra);
}

/// <summary>Changes a picture in place.</summary>
internal interface IExtensionFilter : IExtension
{
    void Apply(Span<byte> bgra, int width, int height);
}

/// <summary>Receives a copy of the program picture. Off until the host turns it on.</summary>
internal interface IExtensionOutput : IExtension
{
    void Receive(ReadOnlySpan<byte> bgra, int width, int height);
}
