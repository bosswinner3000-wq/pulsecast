using System.Runtime.InteropServices;

namespace PulseCast.App.Capture.Camera;

internal sealed class WindowsMediaFoundationCameraSource : IVideoCaptureSource
{
    private readonly object _callbackGate = new();
    private readonly SemaphoreSlim _stopGate = new(1, 1);
    private readonly CaptureMonotonicClock _clock = new();
    private readonly SourceReaderCallback _callback;
    private readonly CameraFrameBufferPool _buffers = new();
    private readonly Action<byte[]> _returnBuffer;
    private readonly TaskCompletionSource _flushed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private IMFMediaSource? _mediaSource;
    private IMFSourceReader? _reader;
    private BoundedSampleQueue<VideoFrameSample>? _sink;
    private PrivacyGate? _privacy;
    private CopyAccounting? _copies;
    private int _width;
    private int _height;
    private int _stride;
    private int _generation;
    private int _closed;
    private int _stopping;
    private int _started;
    private int _failureHResult;
    private bool _disposed;

    public WindowsMediaFoundationCameraSource(CameraDeviceInfo device, CameraCaptureMode mode)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(mode);
        DisplayName = device.PlainName;
        _width = mode.Width;
        _height = mode.Height;
        _stride = checked(mode.Width * 4);
        _callback = new SourceReaderCallback(this);
        _returnBuffer = _buffers.Return;

        try
        {
            _mediaSource = MediaFoundationDevice.OpenMediaSource(device.Id);
            _reader = MediaFoundationDevice.CreateReader(_mediaSource, _callback);
            MediaFoundationInterop.Check(_reader.SetStreamSelection(MediaFoundationInterop.AllStreams, false));
            MediaFoundationInterop.Check(_reader.SetStreamSelection(MediaFoundationInterop.FirstVideoStream, true));
            ConfigureOutput(mode);
            RefreshOutputFormat();
        }
        catch
        {
            ShutdownResources();
            throw;
        }
    }

    public string DisplayName { get; }
    public int Width => Volatile.Read(ref _width);
    public int Height => Volatile.Read(ref _height);
    public int Generation => Volatile.Read(ref _generation);
    public bool IsClosed => Volatile.Read(ref _closed) != 0;
    public int? FailureHResult
    {
        get
        {
            var hresult = Volatile.Read(ref _failureHResult);
            return hresult == 0 ? null : hresult;
        }
    }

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
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (IsClosed)
        {
            throw new InvalidOperationException("The camera capture source is closed.");
        }

        if (Interlocked.CompareExchange(ref _started, 1, 0) != 0)
        {
            throw new InvalidOperationException("The camera capture source has already been started.");
        }

        _sink = sink;
        _privacy = privacy;
        _copies = copies;
        Interlocked.Increment(ref _generation);
        var reader = _reader ?? throw new InvalidOperationException("The camera reader is unavailable.");
        var hr = reader.ReadSample(
            MediaFoundationInterop.FirstVideoStream,
            0,
            IntPtr.Zero,
            IntPtr.Zero,
            IntPtr.Zero,
            IntPtr.Zero);
        if (hr < 0)
        {
            Interlocked.Exchange(ref _started, 0);
            throw new COMException("Could not start camera frame delivery.", hr);
        }

        SizeChanged?.Invoke(Width, Height);
        return Task.CompletedTask;
    }

    public async Task StopAsync()
    {
        await _stopGate.WaitAsync().ConfigureAwait(false);
        try
        {
            Interlocked.Exchange(ref _closed, 1);
            IMFSourceReader? reader;
            lock (_callbackGate)
            {
                // Read requests happen under this lock, so none can start after this point.
                Interlocked.Exchange(ref _stopping, 1);
                reader = _reader;
            }

            if (reader is null)
            {
                return;
            }

            Task? flushed = null;
            try
            {
                if (reader.Flush(MediaFoundationInterop.FirstVideoStream) >= 0)
                {
                    flushed = _flushed.Task;
                }
            }
            catch
            {
                // A disconnected device can reject Flush; Shutdown is still required.
            }

            lock (_callbackGate)
            {
                _sink = null;
                _privacy = null;
                _copies = null;
            }

            _ = await CameraReaderTeardown.RunAsync(
                flushed,
                TimeSpan.FromSeconds(2),
                shutdownDevice: () =>
                {
                    try { _mediaSource?.Shutdown(); } catch { /* Device teardown is best-effort. */ }
                },
                release: () =>
                {
                    lock (_callbackGate)
                    {
                        ShutdownResources();
                    }
                }).ConfigureAwait(false);
        }
        finally
        {
            _stopGate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await StopAsync().ConfigureAwait(false);
    }

    private void ConfigureOutput(CameraCaptureMode mode)
    {
        SelectNativeMode(mode);
        MediaFoundationInterop.Check(MediaFoundationInterop.MFCreateMediaType(out var target));
        try
        {
            MediaFoundationInterop.Check(target.SetGUID(MediaFoundationInterop.MajorType, MediaFoundationInterop.MediaTypeVideo));
            MediaFoundationInterop.Check(target.SetGUID(MediaFoundationInterop.Subtype, MediaFoundationInterop.VideoFormatRgb32));
            MediaFoundationInterop.Check(target.SetUINT64(
                MediaFoundationInterop.FrameSize,
                MediaFoundationInterop.PackRatio((uint)mode.Width, (uint)mode.Height)));
            var (rateNumerator, rateDenominator) = mode.CaptureFrameRate;
            MediaFoundationInterop.Check(target.SetUINT64(
                MediaFoundationInterop.FrameRate,
                MediaFoundationInterop.PackRatio(rateNumerator, rateDenominator)));
            MediaFoundationInterop.Check(target.SetUINT32(
                MediaFoundationInterop.DefaultStride,
                unchecked((uint)checked(mode.Width * 4))));
            MediaFoundationInterop.Check(_reader!.SetCurrentMediaType(
                MediaFoundationInterop.FirstVideoStream,
                IntPtr.Zero,
                target));
        }
        finally
        {
            MediaFoundationInterop.Release(ref target);
        }
    }

    private void SelectNativeMode(CameraCaptureMode mode)
    {
        for (uint index = 0; index < 1024; index++)
        {
            var hr = _reader!.GetNativeMediaType(MediaFoundationInterop.FirstVideoStream, index, out var native);
            if (hr < 0)
            {
                if (hr == MediaFoundationInterop.NoMoreTypes)
                {
                    return;
                }

                MediaFoundationInterop.Check(hr);
            }

            try
            {
                if (MediaFoundationDevice.TryMatchMode(native, mode))
                {
                    MediaFoundationInterop.Check(_reader.SetCurrentMediaType(
                        MediaFoundationInterop.FirstVideoStream,
                        IntPtr.Zero,
                        native));
                    return;
                }
            }
            finally
            {
                MediaFoundationInterop.Release(ref native);
            }
        }
    }

    private void RefreshOutputFormat()
    {
        IMFMediaType? current = null;
        try
        {
            MediaFoundationInterop.Check(_reader!.GetCurrentMediaType(MediaFoundationInterop.FirstVideoStream, out current));
            MediaFoundationInterop.Check(current.GetUINT64(MediaFoundationInterop.FrameSize, out var packedSize));
            var (width, height) = MediaFoundationInterop.UnpackRatio(packedSize);
            if (width == 0 || height == 0 || width > int.MaxValue || height > int.MaxValue)
            {
                throw new InvalidOperationException("The camera reported an invalid frame size.");
            }

            var stride = (int)(width * 4);
            if (current.GetUINT32(MediaFoundationInterop.DefaultStride, out var reportedStride) >= 0)
            {
                stride = unchecked((int)reportedStride);
            }

            var changed = (int)width != Width || (int)height != Height;
            Volatile.Write(ref _width, (int)width);
            Volatile.Write(ref _height, (int)height);
            Volatile.Write(ref _stride, stride);
            if (changed)
            {
                SizeChanged?.Invoke((int)width, (int)height);
            }
        }
        finally
        {
            MediaFoundationInterop.Release(ref current);
        }
    }

    private void OnReadSample(int status, uint streamFlags, long timestamp, IntPtr samplePointer)
    {
        var failed = false;
        int? failureHResult = null;
        lock (_callbackGate)
        {
            if (Volatile.Read(ref _stopping) != 0 || _reader is null)
            {
                return;
            }

            if (status < 0)
            {
                failed = true;
                failureHResult = status;
            }
            else
            {
                try
                {
                    if ((streamFlags & MediaFoundationInterop.CurrentMediaTypeChanged) != 0)
                    {
                        RefreshOutputFormat();
                    }

                    if (samplePointer != IntPtr.Zero && _privacy?.TryAdmit() == true)
                    {
                        PublishSample(samplePointer);
                    }

                    if ((streamFlags & MediaFoundationInterop.EndOfStream) != 0)
                    {
                        failed = true;
                    }
                }
                catch (COMException ex)
                {
                    failed = true;
                    failureHResult = ex.HResult;
                }
                catch (Exception) when (samplePointer != IntPtr.Zero)
                {
                    _copies?.AddDroppedVideo();
                }

                if (!failed)
                {
                    try
                    {
                        RequestNextSample();
                    }
                    catch (COMException ex)
                    {
                        failed = true;
                        failureHResult = ex.HResult;
                    }
                    catch
                    {
                        failed = true;
                    }
                }
            }
        }

        if (failed)
        {
            FailUnexpectedly(failureHResult);
        }
    }

    private void PublishSample(IntPtr samplePointer)
    {
        IMFSample? sample = null;
        IMFMediaBuffer? buffer = null;
        try
        {
            sample = (IMFSample)Marshal.GetObjectForIUnknown(samplePointer);
            MediaFoundationInterop.Check(sample.ConvertToContiguousBuffer(out buffer));
            MediaFoundationInterop.Check(buffer.Lock(out var bytes, out _, out var currentLength));
            byte[] frame;
            try
            {
                frame = MediaFoundationFrameConverter.CopyBgra32(
                    bytes,
                    checked((int)currentLength),
                    Volatile.Read(ref _stride),
                    Width,
                    Height,
                    _buffers);
            }
            finally
            {
                buffer.Unlock();
            }

            var sink = _sink;
            var copies = _copies;
            if (sink is null || copies is null || Volatile.Read(ref _stopping) != 0)
            {
                _buffers.Return(frame);
                return;
            }

            copies.AddCpuFormatConversion(frame.Length);
            var video = new VideoFrameSample(Width, Height, _clock.Timestamp100Ns(), Generation, frame);
            video.ReleaseOnDispose(_returnBuffer);
            var droppedBefore = sink.DroppedCount;
            sink.TryEnqueue(video);
            if (sink.DroppedCount > droppedBefore)
            {
                copies.AddDroppedVideo();
            }

            // Queue admission is not published output; CapturePipeBridge counts actual pipe writes.
        }
        finally
        {
            MediaFoundationInterop.Release(ref buffer);
            MediaFoundationInterop.Release(ref sample);
        }
    }

    private void RequestNextSample()
    {
        if (Volatile.Read(ref _stopping) != 0 || _reader is null)
        {
            return;
        }

        MediaFoundationInterop.Check(_reader.ReadSample(
            MediaFoundationInterop.FirstVideoStream,
            0,
            IntPtr.Zero,
            IntPtr.Zero,
            IntPtr.Zero,
            IntPtr.Zero));
    }

    private void FailUnexpectedly(int? hresult = null)
    {
        if (hresult is int failure && failure != 0)
        {
            Interlocked.Exchange(ref _failureHResult, failure);
        }

        if (Interlocked.Exchange(ref _closed, 1) != 0)
        {
            return;
        }

        Interlocked.Exchange(ref _stopping, 1);
        try { _sink?.Flush(); } catch { /* Queue may already be disposed by the owner. */ }
        SourceClosed?.Invoke();
        _ = Task.Run(StopAsync);
    }

    private void OnFlush() => _flushed.TrySetResult();

    private void ShutdownResources()
    {
        MediaFoundationInterop.Release(ref _reader);
        MediaFoundationDevice.Shutdown(ref _mediaSource);
    }

    [ComVisible(true)]
    [ClassInterface(ClassInterfaceType.None)]
    [Guid("A7B2DF21-E367-4E7F-936F-C071B0A3B343")]
    private sealed class SourceReaderCallback : IMFSourceReaderCallback
    {
        private readonly WindowsMediaFoundationCameraSource _owner;

        public SourceReaderCallback(WindowsMediaFoundationCameraSource owner) => _owner = owner;

        public int OnReadSample(int status, uint streamIndex, uint streamFlags, long timestamp, IntPtr sample)
        {
            try
            {
                _owner.OnReadSample(status, streamFlags, timestamp, sample);
            }
            catch
            {
                _owner.FailUnexpectedly();
            }

            return 0;
        }

        public int OnFlush(uint streamIndex)
        {
            _owner.OnFlush();
            return 0;
        }

        public int OnEvent(uint streamIndex, IntPtr mediaEvent) => 0;
    }
}
