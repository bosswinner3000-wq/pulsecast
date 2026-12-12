namespace PulseCast.App.Capture;

/// <summary>How a capture frame is mapped onto the fixed encoder canvas.</summary>
public enum CompositionMode
{
    /// <summary>Preserve aspect; pad with black bars (default).</summary>
    Letterbox = 0,

    /// <summary>Preserve aspect; crop overflow centered on the canvas.</summary>
    Crop = 1,

    /// <summary>Stretch to fill; may distort aspect.</summary>
    Scale = 2
}
