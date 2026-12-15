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

        if (!layer.Visible
            || nx < layer.X
            || ny < layer.Y
            || nx > layer.X + layer.Width
            || ny > layer.Y + layer.Height)
        {
            return Handle.None;
        }

        var right = layer.X + layer.Width;
        var bottom = layer.Y + layer.Height;
        var hs = Math.Clamp(handleSize, 0.01f, 0.08f);

        if (nx <= layer.X + hs && ny <= layer.Y + hs)
        {
            return Handle.NorthWest;
        }

        if (nx >= right - hs && ny <= layer.Y + hs)
        {
            return Handle.NorthEast;
        }

        if (nx <= layer.X + hs && ny >= bottom - hs)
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

        switch (handle)
        {
            case Handle.Body:
                layer.X += dx;
                layer.Y += dy;
                break;
            case Handle.SouthEast:
                layer.Width += dx;
                layer.Height += dy;
                break;
            case Handle.SouthWest:
                layer.X += dx;
                layer.Width -= dx;
                layer.Height += dy;
                break;
            case Handle.NorthEast:
                layer.Y += dy;
                layer.Width += dx;
                layer.Height -= dy;
                break;
            case Handle.NorthWest:
                layer.X += dx;
                layer.Y += dy;
                layer.Width -= dx;
                layer.Height -= dy;
                break;
        }

        layer.ClampGeometry();
    }
}
