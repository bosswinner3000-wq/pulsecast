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
    internal bool IsBackdrop(PreviewLayer layer) => IsCameraOnly && IsBackdrop(layer, StandIn());

    internal static bool IsBackdrop(PreviewLayer layer, PreviewLayer? standIn) =>
        layer.Kind == PreviewLayerKind.CameraStub || ReferenceEquals(layer, standIn);

    /// <summary>The first live device on its own layer when no camera is showing, or null.</summary>
    internal PreviewLayer? StandIn()
    {
        if (_layouts is not { Current: NamedLayoutKind.Camera } layouts) return null;
        PreviewLayer? first = null;
        foreach (var layer in layouts.Layers)
        {
            if (!layer.Visible || !layer.IsBoundToDevice) continue;
            if (layer.Kind == PreviewLayerKind.CameraStub) return null;
            if (Camera.CameraLayerBinder.KindForLayer(layer.Kind) is not null) first ??= layer;
        }

        return first;
    }

    /// <summary>Fills a frame with opaque black, replacing the screen in the Camera layout.</summary>
    internal static void FillBlack(byte[] frame) =>
        System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(frame.AsSpan()).Fill(0xFF000000u);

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
