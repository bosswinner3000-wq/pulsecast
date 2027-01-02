using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using PulseCast.App.Branding;

namespace PulseCast.App.UI;

/// <summary>Loads the shared PulseCast icon and logo for WinForms windows.</summary>
internal static class BrandLogo
{
    private static readonly Lazy<Icon> SharedIcon = new(() =>
    {
        using var stream = new MemoryStream(BrandAssets.Read(BrandAssets.Icon));
        return new Icon(stream);
    });

    private static readonly Lazy<Bitmap> SharedMark = new(() =>
    {
        using var stream = new MemoryStream(BrandAssets.Read(BrandAssets.MarkPng));
        using var image = Image.FromStream(stream);
        return new Bitmap(image);
    });

    public static Icon WindowIcon => SharedIcon.Value;

    public static Image Mark => SharedMark.Value;
}

/// <summary>Decorative logo mark. The text beside it carries the product name for screen readers.</summary>
internal sealed class BrandLogoBox : Control
{
    public BrandLogoBox(int size)
    {
        SetStyle(ControlStyles.SupportsTransparentBackColor | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        BackColor = Color.Transparent;
        TabStop = false;
        Size = new Size(size, size);
        AccessibleRole = AccessibleRole.Graphic;
        AccessibleName = "PulseCast logo";
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var side = Math.Min(ClientSize.Width, ClientSize.Height);
        if (side <= 0)
        {
            return;
        }

        e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        e.Graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
        e.Graphics.DrawImage(BrandLogo.Mark, new Rectangle((ClientSize.Width - side) / 2, (ClientSize.Height - side) / 2, side, side));
    }
}
