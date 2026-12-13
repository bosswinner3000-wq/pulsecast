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
    private readonly CoalescedUiMarshal _uiMarshal = new();
    private readonly Action _refreshFromSlot;
    private Bitmap? _frameBitmap;
    private byte[] _pixels = Array.Empty<byte>();
    private string _statusText = IdleStatusText;
    private bool _privacyCover;

    public HonestPreviewSurface(PreviewFrameSlot slot)
    {
        _slot = slot ?? throw new ArgumentNullException(nameof(slot));
        _refreshFromSlot = RefreshFromSlot;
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

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (!IsDisposed)
        {
            RefreshFromSlot();
        }
    }

    private void OnSlotChanged()
    {
        // InvokeRequired throws when the handle does not exist yet, and BeginInvoke
        // from the encode thread must not queue one callback per frame.
        if (IsDisposed || !IsHandleCreated)
        {
            return;
        }

        _uiMarshal.TrySchedule(
            canMarshal: true,
            invokeRequired: InvokeRequired,
            beginInvoke: action => BeginInvoke(action),
            refresh: _refreshFromSlot);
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

        if (TryReadFrame(out var width, out var height))
        {
            _statusText = "Live composite (same canvas as encode; camera overlay deferred).";
            BlitReusable(width, height);
        }
        else
        {
            _statusText = IdleStatusText;
            _frameBitmap?.Dispose();
            _frameBitmap = null;
        }

        Invalidate();
    }

    private bool TryReadFrame(out int width, out int height)
    {
        if (_slot.TryCopyLatest(_pixels, out width, out height))
        {
            return true;
        }

        if (width <= 0 || height <= 0)
        {
            return false;
        }

        _pixels = new byte[checked(width * height * 4)];
        return _slot.TryCopyLatest(_pixels, out width, out height);
    }

    private void BlitReusable(int width, int height)
    {
        if (_frameBitmap is null || _frameBitmap.Width != width || _frameBitmap.Height != height)
        {
            _frameBitmap?.Dispose();
            _frameBitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        }

        var data = _frameBitmap.LockBits(
            new Rectangle(0, 0, width, height),
            ImageLockMode.WriteOnly,
            PixelFormat.Format32bppArgb);
        try
        {
            // WinForms expects BGRA in memory for Format32bppArgb on little-endian Windows.
            var rowBytes = width * 4;
            if (data.Stride == rowBytes)
            {
                Marshal.Copy(_pixels, 0, data.Scan0, Math.Min(_pixels.Length, rowBytes * height));
            }
            else
            {
                for (var y = 0; y < height; y++)
                {
                    Marshal.Copy(_pixels, y * rowBytes, IntPtr.Add(data.Scan0, y * data.Stride), rowBytes);
                }
            }
        }
        finally
        {
            _frameBitmap.UnlockBits(data);
        }
    }
}
