using System.Runtime.Versioning;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;

namespace PulseCast.App.Capture.Wgc;

/// <summary>
/// WGC frame source with explicit GPU→CPU BGRA readback (compatibility bridge for FFmpeg rawvideo).
/// Handles resize, closure, and generation IDs. Minimized/zero-size sources skip publishing frames.
/// </summary>
[SupportedOSPlatform("windows10.0.19041")]
public sealed class WgcCaptureSource : IVideoCaptureSource
{
    private readonly GraphicsCaptureItem _item;
    private readonly CaptureMonotonicClock _clock = new();
    private IntPtr _d3dDevice;
    private IntPtr _d3dContext;
    private IDirect3DDevice? _winrtDevice;
    private Direct3D11CaptureFramePool? _framePool;
    private GraphicsCaptureSession? _session;
    private BoundedSampleQueue<VideoFrameSample>? _sink;
    private PrivacyGate? _privacy;
    private CopyAccounting? _copies;
    private int _generation;
    private int _width;
    private int _height;
    private int _closed;
    private readonly object _gate = new();

    public WgcCaptureSource(GraphicsCaptureItem item)
    {
        _item = item ?? throw new ArgumentNullException(nameof(item));
        DisplayName = item.DisplayName;
        _width = Math.Max(1, item.Size.Width);
        _height = Math.Max(1, item.Size.Height);
        item.Closed += OnItemClosed;
    }

    public string DisplayName { get; }
    public int Width => Volatile.Read(ref _width);
    public int Height => Volatile.Read(ref _height);
    public int Generation => Volatile.Read(ref _generation);
    public bool IsClosed => Volatile.Read(ref _closed) != 0;

    public event Action? SourceClosed;
    public event Action<int, int>? SizeChanged;

    public Task StartAsync(
        BoundedSampleQueue<VideoFrameSample> sink,
        PrivacyGate privacy,
        CopyAccounting copies,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sink);
        ArgumentNullException.ThrowIfNull(privacy);
        ArgumentNullException.ThrowIfNull(copies);
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            if (IsClosed)
            {
                throw new InvalidOperationException("Capture source is already closed.");
            }

            StopCore_NoLock();
            Interlocked.Increment(ref _generation);
            _sink = sink;
            _privacy = privacy;
            _copies = copies;

            D3D11Interop.CreateDevices(out _d3dDevice, out _d3dContext, out _winrtDevice);
            var size = _item.Size;
            _width = Math.Max(1, size.Width);
            _height = Math.Max(1, size.Height);

            _framePool = Direct3D11CaptureFramePool.CreateFreeThreaded(
                _winrtDevice,
                DirectXPixelFormat.B8G8R8A8UIntNormalized,
                2,
                size);
            _framePool.FrameArrived += OnFrameArrived;
            _session = _framePool.CreateCaptureSession(_item);
            _session.IsCursorCaptureEnabled = true;
            _session.StartCapture();
        }

        return Task.CompletedTask;
    }

    public Task StopAsync()
    {
        lock (_gate)
        {
            StopCore_NoLock();
        }

        return Task.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
        _item.Closed -= OnItemClosed;
        Interlocked.Exchange(ref _closed, 1);
    }

    private void OnItemClosed(GraphicsCaptureItem sender, object args)
    {
        Interlocked.Exchange(ref _closed, 1);
        try { _sink?.Flush(); } catch { /* ignore */ }
        SourceClosed?.Invoke();
        _ = StopAsync();
    }

    private void OnFrameArrived(Direct3D11CaptureFramePool sender, object args)
    {
        var sink = _sink;
        var privacy = _privacy;
        var copies = _copies;
        if (sink is null || privacy is null || copies is null || IsClosed)
        {
            using var discard = sender.TryGetNextFrame();
            return;
        }

        using var frame = sender.TryGetNextFrame();
        if (frame is null)
        {
            return;
        }

        try
        {
            var contentSize = frame.ContentSize;
            var w = contentSize.Width;
            var h = contentSize.Height;
            if (w <= 0 || h <= 0)
            {
                // Minimized / zero-size — do not publish stale pixels.
                return;
            }

            if (w != Width || h != Height)
            {
                Volatile.Write(ref _width, w);
                Volatile.Write(ref _height, h);
                SizeChanged?.Invoke(w, h);
                try
                {
                    sender.Recreate(
                        _winrtDevice,
                        DirectXPixelFormat.B8G8R8A8UIntNormalized,
                        2,
                        contentSize);
                }
                catch
                {
                    // Recreate can fail during teardown; skip frame.
                    return;
                }
            }

            if (!privacy.TryAdmit())
            {
                return;
            }

            var bgra = D3D11Interop.ReadBgra(_d3dDevice, _d3dContext, frame.Surface, w, h, copies);
            var sample = new VideoFrameSample(w, h, _clock.Timestamp100Ns(), Generation, bgra);
            var before = sink.DroppedCount;
            sink.TryEnqueue(sample);
            if (sink.DroppedCount > before)
            {
                copies.AddDroppedVideo();
            }
        }
        catch
        {
            // Frame path must not crash the UI/capture session; drops are acceptable under pressure.
            copies.AddDroppedVideo();
        }
    }

    private void StopCore_NoLock()
    {
        if (_framePool is not null)
        {
            _framePool.FrameArrived -= OnFrameArrived;
        }

        try { _session?.Dispose(); } catch { /* ignore */ }
        _session = null;
        try { _framePool?.Dispose(); } catch { /* ignore */ }
        _framePool = null;
        try { _winrtDevice?.Dispose(); } catch { /* ignore */ }
        _winrtDevice = null;

        if (_d3dContext != IntPtr.Zero)
        {
            MarshalRelease(_d3dContext);
            _d3dContext = IntPtr.Zero;
        }

        if (_d3dDevice != IntPtr.Zero)
        {
            MarshalRelease(_d3dDevice);
            _d3dDevice = IntPtr.Zero;
        }

        _sink = null;
        _privacy = null;
        _copies = null;
    }

    private static void MarshalRelease(IntPtr p)
    {
        if (p != IntPtr.Zero)
        {
            System.Runtime.InteropServices.Marshal.Release(p);
        }
    }
}
