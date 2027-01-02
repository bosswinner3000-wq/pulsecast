namespace PulseCast.App.Capture;

/// <summary>
/// Portrait-canvas geometry for one shared layer id. Normalized 0–1 on the
/// vertical canvas — independent of the landscape preview layout.
/// </summary>
public sealed class VerticalLayerPlacement
{
    public float X { get; set; }
    public float Y { get; set; }
    public float Width { get; set; } = PreviewLayer.MinNormalizedSize;
    public float Height { get; set; } = PreviewLayer.MinNormalizedSize;
    public float CropLeft { get; set; }
    public float CropTop { get; set; }
    public float CropRight { get; set; }
    public float CropBottom { get; set; }

    /// <summary>Trims the edges evenly so the picture fills the box without stretching.</summary>
    internal bool FillsBox { get; init; }

    public void Clamp()
    {
        Width = Math.Clamp(Width, PreviewLayer.MinNormalizedSize, 1f);
        Height = Math.Clamp(Height, PreviewLayer.MinNormalizedSize, 1f);
        X = Math.Clamp(X, 0f, 1f - Width);
        Y = Math.Clamp(Y, 0f, 1f - Height);
        CropLeft = Math.Clamp(CropLeft, 0f, 0.9f);
        CropTop = Math.Clamp(CropTop, 0f, 0.9f);
        CropRight = Math.Clamp(CropRight, 0f, 0.9f);
        CropBottom = Math.Clamp(CropBottom, 0f, 0.9f);
        if (CropLeft + CropRight >= 0.95f)
        {
            var scale = 0.94f / (CropLeft + CropRight);
            CropLeft *= scale;
            CropRight *= scale;
        }

        if (CropTop + CropBottom >= 0.95f)
        {
            var scale = 0.94f / (CropTop + CropBottom);
            CropTop *= scale;
            CropBottom *= scale;
        }
    }

    public static VerticalLayerPlacement CreateDefault(PreviewLayerKind kind) =>
        kind switch
        {
            PreviewLayerKind.CameraStub => new VerticalLayerPlacement
            {
                X = 0.12f,
                Y = 0.62f,
                Width = 0.76f,
                Height = 0.30f
            },
            PreviewLayerKind.PhoneStub => new VerticalLayerPlacement
            {
                X = 0.18f,
                Y = 0.12f,
                Width = 0.64f,
                Height = 0.42f
            },
            PreviewLayerKind.CaptureCardStub => new VerticalLayerPlacement
            {
                X = 0.10f,
                Y = 0.10f,
                Width = 0.80f,
                Height = 0.28f
            },
            PreviewLayerKind.VirtualCameraStub => new VerticalLayerPlacement
            {
                X = 0.20f,
                Y = 0.20f,
                Width = 0.60f,
                Height = 0.28f
            },
            PreviewLayerKind.Image => new VerticalLayerPlacement
            {
                X = 0.10f,
                Y = 0.08f,
                Width = 0.36f,
                Height = 0.18f
            },
            PreviewLayerKind.Text => new VerticalLayerPlacement
            {
                X = 0.10f,
                Y = 0.88f,
                Width = 0.80f,
                Height = 0.08f
            },
            _ => new VerticalLayerPlacement
            {
                X = 0.1f,
                Y = 0.1f,
                Width = 0.3f,
                Height = 0.2f
            }
        };
}
