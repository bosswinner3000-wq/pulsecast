namespace PulseCast.App.Capture;

/// <summary>Normalized-space hit testing and drag/resize for preview layers.</summary>
public static class PreviewLayerHitTest
{
    public enum Handle
    {
        None,
        Body,
        NorthWest,
        NorthEast,
        SouthWest,
        SouthEast
    }

    public const float DefaultHandleSize = 0.035f;

    public static Handle Hit(PreviewLayer layer, float nx, float ny, float handleSize = DefaultHandleSize)
    {
        if (layer is null)
        {
            throw new ArgumentNullException(nameof(layer));
        }

        if (!layer.Visible)
        {
            return Handle.None;
        }

        return HitGeometry(layer.X, layer.Y, layer.Width, layer.Height, nx, ny, handleSize);
    }

    public static Handle HitGeometry(
        float x,
        float y,
        float width,
        float height,
        float nx,
        float ny,
        float handleSize = DefaultHandleSize)
    {
        if (nx < x || ny < y || nx > x + width || ny > y + height)
        {
            return Handle.None;
        }

        var right = x + width;
        var bottom = y + height;
        var hs = Math.Clamp(handleSize, 0.01f, 0.08f);

        if (nx <= x + hs && ny <= y + hs)
        {
            return Handle.NorthWest;
        }

        if (nx >= right - hs && ny <= y + hs)
        {
            return Handle.NorthEast;
        }

        if (nx <= x + hs && ny >= bottom - hs)
        {
            return Handle.SouthWest;
        }

        if (nx >= right - hs && ny >= bottom - hs)
        {
            return Handle.SouthEast;
        }

        return Handle.Body;
    }

    public static void ApplyDrag(PreviewLayer layer, Handle handle, float dx, float dy)
    {
        if (layer is null)
        {
            throw new ArgumentNullException(nameof(layer));
        }

        if (handle == Handle.None)
        {
            return;
        }

        var x = layer.X;
        var y = layer.Y;
        var width = layer.Width;
        var height = layer.Height;
        ApplyDelta(ref x, ref y, ref width, ref height, handle, dx, dy);
        layer.X = x;
        layer.Y = y;
        layer.Width = width;
        layer.Height = height;
        layer.ClampGeometry();
    }

    public static void ApplyDragGeometry(VerticalLayerPlacement placement, Handle handle, float dx, float dy)
    {
        if (placement is null)
        {
            throw new ArgumentNullException(nameof(placement));
        }

        if (handle == Handle.None)
        {
            return;
        }

        var x = placement.X;
        var y = placement.Y;
        var width = placement.Width;
        var height = placement.Height;
        ApplyDelta(ref x, ref y, ref width, ref height, handle, dx, dy);
        placement.X = x;
        placement.Y = y;
        placement.Width = width;
        placement.Height = height;
        placement.Clamp();
    }

    private static void ApplyDelta(
        ref float x,
        ref float y,
        ref float width,
        ref float height,
        Handle handle,
        float dx,
        float dy)
    {
        switch (handle)
        {
            case Handle.Body:
                x += dx;
                y += dy;
                break;
            case Handle.SouthEast:
                width += dx;
                height += dy;
                break;
            case Handle.SouthWest:
                x += dx;
                width -= dx;
                height += dy;
                break;
            case Handle.NorthEast:
                y += dy;
                width += dx;
                height -= dy;
                break;
            case Handle.NorthWest:
                x += dx;
                y += dy;
                width -= dx;
                height -= dy;
                break;
        }
    }
}
