using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using PulseCast.App.Capture;
using PulseCast.Studio.ViewModels;
using Handle = PulseCast.App.Capture.PreviewLayerHitTest.Handle;

namespace PulseCast.Studio.Controls;

/// <summary>
/// Outlines over the preview for moving and resizing sources with the mouse. Draws outlines and
/// names only, never captured video, and nothing while everything is hidden.
/// </summary>
public sealed class LayerOverlay : FrameworkElement
{
    private SourcesViewModel? _sources;
    private PreviewImage? _preview;
    private Handle _handle;
    private string? _dragId;
    private Point _last;
    private bool _dragVertical;

    public LayerOverlay()
    {
        ClipToBounds = true;
        DataContextChanged += (_, _) =>
        {
            if (_sources is not null) _sources.Refreshed -= InvalidateVisual;
            _sources = DataContext as SourcesViewModel;
            if (_sources is not null) _sources.Refreshed += InvalidateVisual;
            InvalidateVisual();
        };
        Loaded += (_, _) =>
        {
            if (_preview is not null || Parent is not System.Windows.Controls.Panel panel) return;
            _preview = panel.Children.OfType<PreviewImage>().FirstOrDefault();
            if (_preview is not null)
                System.ComponentModel.DependencyPropertyDescriptor.FromProperty(PreviewImage.HasFrameProperty, typeof(PreviewImage))
                    .AddValueChanged(_preview, (_, _) => InvalidateVisual());
        };
    }

    private bool Active => _sources is { IsCovered: false } && ActualWidth > 0 && ActualHeight > 0;

    /// <summary>The area the picture fills inside this control.</summary>
    private Rect Area
    {
        get
        {
            double w = ActualWidth, h = ActualHeight;
            if (_preview is { HasFrame: true, Source: { Width: > 0, Height: > 0 } s })
            {
                var scale = Math.Min(w / s.Width, h / s.Height);
                return new Rect((w - s.Width * scale) / 2, (h - s.Height * scale) / 2, s.Width * scale, s.Height * scale);
            }

            return new Rect(0, 0, w, h);
        }
    }

    private (float X, float Y) Normalize(Point p)
    {
        var a = Area;
        return ((float)((p.X - a.X) / a.Width), (float)((p.Y - a.Y) / a.Height));
    }

    private (PreviewLayer? Layer, Handle Handle) Hit(Point p)
    {
        if (!Active) return (null, Handle.None);
        var (x, y) = Normalize(p);
        var graph = _sources!.Graph;
        if (graph.Selected is { } selected)
        {
            var handle = _sources.HitBox(selected, x, y);
            if (handle is not (Handle.None or Handle.Body)) return (selected, handle);
        }

        return _sources.HitLayer(x, y) is { } hit ? (hit, Handle.Body) : (null, Handle.None);
    }

    internal bool BeginDrag(Point p)
    {
        var (layer, handle) = Hit(p);
        if (layer is null) return false;
        (_dragId, _handle, _last, _dragVertical) = (layer.Id, handle, p, _sources!.EditVertical);
        if (!ReferenceEquals(_sources!.Graph.Selected, layer)) _sources.Graph.Select(layer.Id);
        return true;
    }

    internal void DragTo(Point p)
    {
        if (_dragId is null || !Active || _dragVertical != _sources!.EditVertical) return;
        var a = Area;
        var (dx, dy) = ((float)((p.X - _last.X) / a.Width), (float)((p.Y - _last.Y) / a.Height));
        _last = p;
        _sources.Drag(_dragId, _handle, dx, dy);
    }

    internal void EndDrag() => (_dragId, _handle) = (null, Handle.None);

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (!BeginDrag(e.GetPosition(this))) return;
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        if (_dragId is not null)
        {
            DragTo(p);
            return;
        }

        Cursor = Hit(p).Handle switch
        {
            Handle.Body => Cursors.SizeAll,
            Handle.NorthWest or Handle.SouthEast => Cursors.SizeNWSE,
            Handle.NorthEast or Handle.SouthWest => Cursors.SizeNESW,
            _ => null
        };
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        EndDrag();
        ReleaseMouseCapture();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e) => EndDrag();

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        if (!Active) return;
        var a = Area;
        var idle = _preview is not { HasFrame: true };
        var accent = Brush("AccentBrush");
        var graph = _sources!.Graph;
        foreach (var layer in graph.Layers)
        {
            var selected = ReferenceEquals(layer, graph.Selected);
            if (!layer.Visible || (!idle && !selected)) continue;
            var b = _sources.BoxOf(layer);
            var r = new Rect(a.X + b.X * a.Width, a.Y + b.Y * a.Height, b.Width * a.Width, b.Height * a.Height);
            dc.DrawRectangle(idle ? Brush("ElevatedBrush") : null, new Pen(selected ? accent : Brush("BorderBrush"), selected ? 2 : 1), r);
            if (idle && r.Width > 24 && r.Height > 16)
            {
                var label = layer.Kind == PreviewLayerKind.Text ? layer.TextContent : layer.DisplayName;
                var text = new FormattedText(label, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 12,
                    Brush("ForegroundBrush"), VisualTreeHelper.GetDpi(this).PixelsPerDip)
                {
                    MaxTextWidth = r.Width - 12, MaxTextHeight = r.Height - 4, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis
                };
                dc.DrawText(text, new Point(r.X + 6, r.Y + (r.Height - text.Height) / 2));
            }

            if (!selected) continue;
            foreach (var c in new[] { r.TopLeft, r.TopRight, r.BottomLeft, r.BottomRight })
                dc.DrawRectangle(accent, null, new Rect(c.X - 5, c.Y - 5, 10, 10));
        }
    }

    private Brush Brush(string key) => TryFindResource(key) as Brush ?? Brushes.Gray;
}
