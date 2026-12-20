using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using PulseCast.App.Capture;

namespace PulseCast.App.UI;

/// <summary>
/// Dominant WYSIWYG preview: paints the latest composed BGRA canvas (including
/// letterboxing and Milestone 2.2 overlays). Privacy-off clears immediately.
/// Camera remains a stub/placeholder until a live source exists.
/// </summary>
public sealed class HonestPreviewSurface : Panel
{
    public const string IdleStatusText =
        "Large honest preview — composed output plus short overlay list.\r\n"
        + "Camera layer is a placeholder until a live source/picker lands (deferred).\r\n"
        + "Drag layers on the preview; crop/opacity live in the light inspector.";

    public const string PrivacyCoverText = "Privacy off — preview cleared.";

    private readonly PreviewFrameSlot _slot;
    private readonly PreviewLayerGraph _layers;
    private readonly CoalescedUiMarshal _uiMarshal = new();
    private readonly Action _refreshFromSlot;
    private Bitmap? _frameBitmap;
    private byte[] _pixels = Array.Empty<byte>();
    private string _statusText = IdleStatusText;
    private bool _privacyCover;
    private bool _dragging;
    private PreviewLayerHitTest.Handle _dragHandle = PreviewLayerHitTest.Handle.None;
    private PointF _lastNorm;
    private PreviewLayer? _dragLayer;

    public HonestPreviewSurface(PreviewFrameSlot slot, PreviewLayerGraph layers)
    {
        _slot = slot ?? throw new ArgumentNullException(nameof(slot));
        _layers = layers ?? throw new ArgumentNullException(nameof(layers));
        _refreshFromSlot = RefreshFromSlot;
        Name = "honestPreviewSurface";
        DoubleBuffered = true;
        Tag = "preview";
        AccessibleName = "Honest video preview";
        AccessibleDescription =
            "Shows the same letterboxed composition sent to the encoder, including overlays. "
            + "Privacy off clears it immediately. Camera layer is a placeholder.";
        ResizeRedraw = true;
        _slot.Changed += OnSlotChanged;
        _layers.Changed += OnLayersChanged;
        Disposed += (_, _) =>
        {
            _slot.Changed -= OnSlotChanged;
            _layers.Changed -= OnLayersChanged;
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

        var dest = Rectangle.Empty;
        if (_frameBitmap is not null)
        {
            dest = FitContain(_frameBitmap.Size, ClientSize);
            g.DrawImage(_frameBitmap, dest);
        }
        else
        {
            DrawCenteredStatus(g, _statusText, ForeColor);
            dest = FitContain(new Size(16, 9), ClientSize);
            PaintIdleLayers(g, dest);
        }

        DrawSelectionChrome(g, dest);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (_privacyCover || e.Button != MouseButtons.Left)
        {
            return;
        }

        if (!TryMapToNormalized(e.Location, out var nx, out var ny))
        {
            return;
        }

        var hit = _layers.HitTest(nx, ny);
        if (hit is null)
        {
            return;
        }

        _layers.Select(hit.Id);
        _dragLayer = hit;
        _dragHandle = PreviewLayerHitTest.Hit(hit, nx, ny);
        _dragging = _dragHandle != PreviewLayerHitTest.Handle.None;
        _lastNorm = new PointF(nx, ny);
        Capture = true;
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_dragging || _dragLayer is null)
        {
            return;
        }

        if (!TryMapToNormalized(e.Location, out var nx, out var ny))
        {
            return;
        }

        var dx = nx - _lastNorm.X;
        var dy = ny - _lastNorm.Y;
        _lastNorm = new PointF(nx, ny);
        PreviewLayerHitTest.ApplyDrag(_dragLayer, _dragHandle, dx, dy);
        _layers.NotifyMutated();
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _dragging = false;
        _dragHandle = PreviewLayerHitTest.Handle.None;
        _dragLayer = null;
        Capture = false;
    }

    private void PaintIdleLayers(Graphics g, Rectangle dest)
    {
        if (dest.Width <= 0 || dest.Height <= 0)
        {
            return;
        }

        foreach (var layer in _layers.Layers)
        {
            if (!layer.Visible)
            {
                continue;
            }

            var rect = MapLayerRect(layer, dest);
            using var fill = new SolidBrush(Color.FromArgb(
                (int)(180 * Math.Clamp(layer.Opacity, 0f, 1f)),
                layer.Kind == PreviewLayerKind.CameraStub ? layer.StubR : 40,
                layer.Kind == PreviewLayerKind.CameraStub ? layer.StubG : 120,
                layer.Kind == PreviewLayerKind.CameraStub ? layer.StubB : 180));
            g.FillRectangle(fill, rect);
            using var pen = new Pen(Color.FromArgb(200, 235, 242, 246), 1f);
            g.DrawRectangle(pen, rect);
            var label = layer.IsCameraStub ? "Camera (placeholder)" : layer.DisplayName;
            if (layer.Kind == PreviewLayerKind.Text)
            {
                label = layer.TextContent;
            }

            TextRenderer.DrawText(
                g,
                label,
                Font,
                Rectangle.Inflate(rect, -4, -2),
                Color.FromArgb(235, 242, 246),
                TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter);
        }
    }

    private void DrawSelectionChrome(Graphics g, Rectangle dest)
    {
        var selected = _layers.Selected;
        if (selected is null || !selected.Visible || dest.Width <= 0)
        {
            return;
        }

        var rect = MapLayerRect(selected, dest);
        using var pen = new Pen(Color.FromArgb(51, 211, 192), 2f);
        g.DrawRectangle(pen, rect);
        var hs = Math.Max(6, Math.Min(rect.Width, rect.Height) / 8);
        DrawHandle(g, rect.Left, rect.Top, hs);
        DrawHandle(g, rect.Right, rect.Top, hs);
        DrawHandle(g, rect.Left, rect.Bottom, hs);
        DrawHandle(g, rect.Right, rect.Bottom, hs);
    }

    private static void DrawHandle(Graphics g, int x, int y, int size)
    {
        var r = new Rectangle(x - size / 2, y - size / 2, size, size);
        g.FillRectangle(Brushes.White, r);
        g.DrawRectangle(Pens.Black, r);
    }

    private static Rectangle MapLayerRect(PreviewLayer layer, Rectangle dest)
    {
        var x = dest.X + (int)Math.Round(layer.X * dest.Width);
        var y = dest.Y + (int)Math.Round(layer.Y * dest.Height);
        var w = Math.Max(1, (int)Math.Round(layer.Width * dest.Width));
        var h = Math.Max(1, (int)Math.Round(layer.Height * dest.Height));
        return new Rectangle(x, y, w, h);
    }

    private bool TryMapToNormalized(Point client, out float nx, out float ny)
    {
        nx = 0;
        ny = 0;
        var source = _frameBitmap?.Size ?? new Size(16, 9);
        var dest = FitContain(source, ClientSize);
        if (dest.Width <= 0 || dest.Height <= 0 || !dest.Contains(client))
        {
            return false;
        }

        nx = (client.X - dest.X) / (float)dest.Width;
        ny = (client.Y - dest.Y) / (float)dest.Height;
        return true;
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

    private void OnLayersChanged()
    {
        if (IsDisposed || !IsHandleCreated)
        {
            return;
        }

        if (InvokeRequired)
        {
            BeginInvoke(Invalidate);
            return;
        }

        Invalidate();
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
            _statusText = "Live composite (same canvas as encode; camera layer is a placeholder).";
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
