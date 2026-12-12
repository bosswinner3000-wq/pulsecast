using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using PulseCast.App.Capture;

namespace PulseCast.App.UI;

/// <summary>
/// Dominant WYSIWYG preview: paints the latest composed BGRA canvas (including
/// letterboxing) and shows an immediate Privacy-off cover. Camera overlay is
/// still deferred — status text states that honestly.
/// </summary>
public sealed class HonestPreviewSurface : Panel
{
    public const string IdleStatusText =
        "Large honest preview — shows the composed output (letterbox/crop).\r\n"
        + "Camera overlay deferred until a camera source/picker lands (1.4/3.x).\r\n"
        + "Start a Windows Capture session to see live frames.";

    public const string PrivacyCoverText = "Privacy off — preview cleared.";

    private readonly PreviewFrameSlot _slot;
    private Bitmap? _frameBitmap;
    private string _statusText = IdleStatusText;
    private bool _privacyCover;

    public HonestPreviewSurface(PreviewFrameSlot slot)
    {
        _slot = slot ?? throw new ArgumentNullException(nameof(slot));
        Name = "honestPreviewSurface";
        DoubleBuffered = true;
        Tag = "preview";
        AccessibleName = "Honest video preview";
        AccessibleDescription =
            "Shows the same letterboxed composition sent to the encoder. Privacy off clears it immediately. Camera overlay is deferred.";
        ResizeRedraw = true;
        _slot.Changed += OnSlotChanged;
        Disposed += (_, _) =>
        {
            _slot.Changed -= OnSlotChanged;
            _frameBitmap?.Dispose();
            _frameBitmap = null;
        };
    }

    public bool IsPrivacyCoverVisible => _privacyCover;

    public string StatusText => _statusText;

    public void ApplyTheme(Color previewBackground, Color mutedForeground)
    {
        BackColor = previewBackground;
        ForeColor = mutedForeground;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.Clear(BackColor);

        if (_privacyCover)
        {
            using var brush = new SolidBrush(Color.FromArgb(18, 18, 18));
            g.FillRectangle(brush, ClientRectangle);
            DrawCenteredStatus(g, PrivacyCoverText, Color.FromArgb(220, 220, 220));
            return;
        }

        if (_frameBitmap is not null)
        {
            var dest = FitContain(_frameBitmap.Size, ClientSize);
            g.DrawImage(_frameBitmap, dest);
            return;
        }

        DrawCenteredStatus(g, _statusText, ForeColor);
    }

    private void DrawCenteredStatus(Graphics g, string text, Color color)
    {
        using var brush = new SolidBrush(color);
        using var format = new StringFormat
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center,
            Trimming = StringTrimming.Word
        };
        var bounds = Rectangle.Inflate(ClientRectangle, -18, -18);
        g.DrawString(text, Font, brush, bounds, format);
    }

    private static Rectangle FitContain(Size source, Size viewport)
    {
        if (source.Width <= 0 || source.Height <= 0 || viewport.Width <= 0 || viewport.Height <= 0)
        {
            return Rectangle.Empty;
        }

        var scale = Math.Min(
            viewport.Width / (float)source.Width,
            viewport.Height / (float)source.Height);
        var w = Math.Max(1, (int)Math.Round(source.Width * scale));
        var h = Math.Max(1, (int)Math.Round(source.Height * scale));
        var x = (viewport.Width - w) / 2;
        var y = (viewport.Height - h) / 2;
        return new Rectangle(x, y, w, h);
    }

    private void OnSlotChanged()
    {
        if (IsDisposed)
        {
            return;
        }

        if (InvokeRequired)
        {
            BeginInvoke(RefreshFromSlot);
            return;
        }

        RefreshFromSlot();
    }

    private void RefreshFromSlot()
    {
        _privacyCover = _slot.IsPrivacyCoverVisible;
        if (_privacyCover)
        {
            _statusText = PrivacyCoverText;
            _frameBitmap?.Dispose();
            _frameBitmap = null;
            Invalidate();
            return;
        }

        if (_slot.TryGetLatest(out var bgra, out var width, out var height))
        {
            _statusText = "Live composite (same canvas as encode; camera overlay deferred).";
            ReplaceBitmap(bgra, width, height);
        }
        else
        {
            _statusText = IdleStatusText;
            _frameBitmap?.Dispose();
            _frameBitmap = null;
        }

        Invalidate();
    }

    private void ReplaceBitmap(byte[] bgra, int width, int height)
    {
        var bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        var data = bitmap.LockBits(
            new Rectangle(0, 0, width, height),
            ImageLockMode.WriteOnly,
            PixelFormat.Format32bppArgb);
        try
        {
            // WinForms expects BGRA in memory for Format32bppArgb on little-endian Windows.
            Marshal.Copy(bgra, 0, data.Scan0, Math.Min(bgra.Length, width * height * 4));
        }
        finally
        {
            bitmap.UnlockBits(data);
        }

        var previous = _frameBitmap;
        _frameBitmap = bitmap;
        previous?.Dispose();
    }
}
