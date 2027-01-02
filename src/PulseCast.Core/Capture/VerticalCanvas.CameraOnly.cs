namespace PulseCast.App.Capture;

/// <summary>
/// In the Camera layout the vertical canvas shows the camera over black. The camera gets
/// its own placement there, so the user's arrangement returns when that layout ends.
/// </summary>
public sealed partial class VerticalCanvas
{
    private readonly Dictionary<string, VerticalLayerPlacement> _cameraOnly = new(StringComparer.Ordinal);
    private volatile LayoutSession? _layouts;

    internal void FollowLayouts(LayoutSession layouts) => _layouts = layouts;

    /// <summary>Follows the layout viewers see, so a staged layout has no effect.</summary>
    internal bool IsCameraOnly => _layouts?.Current == NamedLayoutKind.Camera;

    /// <summary>True for layers drawn beneath the others, so a full-frame camera hides no overlay.</summary>
    internal bool IsBackdrop(PreviewLayer layer) => layer.Kind == PreviewLayerKind.CameraStub && IsCameraOnly;

    private VerticalLayerPlacement CameraOnlyPlacement(string layerId)
    {
        lock (_gate)
        {
            if (!_cameraOnly.TryGetValue(layerId, out var placement))
            {
                placement = new VerticalLayerPlacement { Width = 1f, Height = 1f, FillsBox = true };
                _cameraOnly[layerId] = placement;
            }

            return placement;
        }
    }

    private bool TrySetCameraOnlyPlacement(string layerId, VerticalLayerPlacement placement)
    {
        if (!placement.FillsBox) return false;
        lock (_gate) _cameraOnly[layerId] = placement;
        Changed?.Invoke();
        return true;
    }

    internal static void FillCrop(int sourceWidth, int sourceHeight, int width, int height,
        ref float left, ref float top, ref float right, ref float bottom)
    {
        var usableWidth = Math.Max(0.01f, 1f - left - right);
        var usableHeight = Math.Max(0.01f, 1f - top - bottom);
        var ratio = sourceWidth * usableWidth / (sourceHeight * usableHeight) / ((float)width / height);
        if (ratio > 1f)
        {
            var trim = usableWidth * (1f - 1f / ratio) / 2f;
            left += trim;
            right += trim;
        }
        else
        {
            var trim = usableHeight * (1f - ratio) / 2f;
            top += trim;
            bottom += trim;
        }
    }
}
