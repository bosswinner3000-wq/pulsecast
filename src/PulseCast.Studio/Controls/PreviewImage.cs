using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PulseCast.App.Capture;

namespace PulseCast.Studio.Controls;

/// <summary>Draws the newest composed frame from the engine.</summary>
public sealed class PreviewImage : Image
{
    public static readonly DependencyProperty HasFrameProperty = DependencyProperty.Register(
        nameof(HasFrame), typeof(bool), typeof(PreviewImage), new PropertyMetadata(false));

    private PreviewFrameSlot? _slot;
    private WriteableBitmap? _bitmap;
    private byte[] _buffer = [];
    private int _pending;
    private bool _covered;

    public bool HasFrame
    {
        get => (bool)GetValue(HasFrameProperty);
        private set => SetValue(HasFrameProperty, value);
    }

    public void Attach(PreviewFrameSlot slot)
    {
        Detach();
        _slot = slot;
        slot.Changed += OnChanged;
        Refresh();
    }

    public void Detach()
    {
        if (_slot is not null) _slot.Changed -= OnChanged;
        _slot = null;
        Clear();
    }

    /// <summary>Keeps the picture off regardless of what the engine holds.</summary>
    public void SetCovered(bool covered)
    {
        _covered = covered;
        Refresh();
    }

    private void OnChanged()
    {
        if (Interlocked.Exchange(ref _pending, 1) != 0) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Render, () =>
        {
            Interlocked.Exchange(ref _pending, 0);
            Refresh();
        });
    }

    internal void Refresh()
    {
        if (_slot is null || _covered)
        {
            Clear();
            return;
        }

        if (!_slot.TryCopyLatest(_buffer, out var width, out var height))
        {
            if (width > 0 && height > 0)
            {
                _buffer = new byte[width * height * 4];
            }

            if (width <= 0 || height <= 0 || !_slot.TryCopyLatest(_buffer, out width, out height))
            {
                Clear();
                return;
            }
        }

        if (_bitmap is null || _bitmap.PixelWidth != width || _bitmap.PixelHeight != height)
        {
            // Bgr32 ignores alpha, which captured frames may leave at zero.
            _bitmap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgr32, null);
            Source = _bitmap;
        }

        _bitmap.WritePixels(new Int32Rect(0, 0, width, height), _buffer, width * 4, 0);
        HasFrame = true;
    }

    private void Clear()
    {
        if (_bitmap is null && !HasFrame) return;
        Source = null;
        _bitmap = null;
        Array.Clear(_buffer);
        HasFrame = false;
    }
}
