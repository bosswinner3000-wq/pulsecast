namespace PulseCast.App.Capture.Camera;

/// <summary>Deterministic solid-frame camera source for tests and non-Windows honesty.</summary>
public sealed class SimulatedCameraCaptureSource : IVideoCaptureSource
{
    private readonly CameraCaptureMode _mode;
    private readonly CaptureMonotonicClock _clock = new();
    private readonly byte _b;
    private readonly byte _g;
    private readonly byte _r;
    private int _generation = 1;
    private int _closed = 1;
    private CancellationTokenSource? _loopCts;
    private Task? _loopTask;

    public SimulatedCameraCaptureSource(
        CameraDeviceInfo device,
        CameraCaptureMode mode,
        byte b = 48,
        byte g = 96,
        byte r = 180)
    {
        ArgumentNullException.ThrowIfNull(device);
        _mode = mode ?? throw new ArgumentNullException(nameof(mode));
        _b = b;
        _g = g;
        _r = r;
        DisplayName = device.PlainName;
        Width = mode.Width;
        Height = mode.Height;
    }

    public string DisplayName { get; }
    public int Width { get; }
    public int Height { get; }
    public int Generation => _generation;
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
        Interlocked.Exchange(ref _closed, 0);
        _loopCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _loopTask = Task.Run(() => PumpAsync(sink, privacy, copies, _loopCts.Token), CancellationToken.None);
        SizeChanged?.Invoke(Width, Height);
        return Task.CompletedTask;
    }

    public void CloseSource()
    {
        if (Interlocked.Exchange(ref _closed, 1) != 0)
        {
            return;
        }

        try { _loopCts?.Cancel(); } catch { /* ignore */ }
        SourceClosed?.Invoke();
    }

    public async Task StopAsync()
    {
        _loopCts?.Cancel();
        if (_loopTask is not null)
        {
            try { await _loopTask.ConfigureAwait(false); } catch { /* ignore */ }
        }

        // Intentional StopAsync / DisposeAsync close the source without SourceClosed.
        // Unexpected capture loss uses CloseSource(), matching the Media Foundation source.
        Interlocked.Exchange(ref _closed, 1);
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
        _loopCts?.Dispose();
        Interlocked.Increment(ref _generation);
    }

    private async Task PumpAsync(
        BoundedSampleQueue<VideoFrameSample> sink,
        PrivacyGate privacy,
        CopyAccounting copies,
        CancellationToken ct)
    {
        var delayMs = Math.Max(1, (int)Math.Round(1000.0 / Math.Max(1, _mode.FramesPerSecond)));
        while (!ct.IsCancellationRequested)
        {
            if (!privacy.TryAdmit())
            {
                try { await Task.Delay(delayMs, ct).ConfigureAwait(false); } catch (OperationCanceledException) { break; }
                continue;
            }

            var byteLength = checked(Width * Height * 4);
            var buf = new byte[byteLength];
            for (var i = 0; i < buf.Length; i += 4)
            {
                buf[i] = _b;
                buf[i + 1] = _g;
                buf[i + 2] = _r;
                buf[i + 3] = 255;
            }

            copies.AddCpuFormatConversion(byteLength);
            var sample = new VideoFrameSample(Width, Height, _clock.Timestamp100Ns(), _generation, buf);
            if (!sink.TryEnqueue(sample))
            {
                copies.AddDroppedVideo();
                sample.Dispose();
            }

            // Queue admission is not published output; CapturePipeBridge counts actual pipe writes.
            try { await Task.Delay(delayMs, ct).ConfigureAwait(false); } catch (OperationCanceledException) { break; }
        }
    }
}

/// <summary>Sim factory used when Media Foundation capture is not wired for this session.</summary>
public sealed class SimulatedCameraCaptureSourceFactory : ICameraCaptureSourceFactory
{
    public string BackendDescription => "Simulated camera capture (solid frames; not a live MF session).";

    public IVideoCaptureSource? TryOpen(CameraDeviceInfo device, CameraCaptureMode mode)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(mode);
        return new SimulatedCameraCaptureSource(device, mode);
    }
}

/// <summary>Opens live BGRA camera frames through an asynchronous Media Foundation source reader.</summary>
public sealed class WindowsCameraCaptureSourceFactory : ICameraCaptureSourceFactory
{
    public string BackendDescription =>
        OperatingSystem.IsWindows()
            ? "Live Media Foundation camera capture (BGRA32 source reader)."
            : "Camera capture unavailable: not Windows.";

    public IVideoCaptureSource? TryOpen(CameraDeviceInfo device, CameraCaptureMode mode)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(mode);
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        if (!device.IsMediaFoundationSymbolicLink)
        {
            throw new InvalidOperationException(
                "This camera was listed without a Media Foundation symbolic link. Refresh the camera list after Media Foundation is available, then choose it again.");
        }

        try
        {
            return new WindowsMediaFoundationCameraSource(device, mode);
        }
        catch (System.Runtime.InteropServices.COMException ex)
        {
            throw CameraCaptureError.Exception(ex.HResult, ex);
        }
    }
}
