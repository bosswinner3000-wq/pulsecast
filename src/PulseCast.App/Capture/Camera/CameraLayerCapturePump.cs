using System.Runtime.InteropServices;

namespace PulseCast.App.Capture.Camera;

/// <summary>
/// Opens bound camera / capture-card sources and copies the latest frame onto
/// preview layers. When open fails or a device disconnects, layers fall back to
/// stub colors and a plain-language capture issue.
/// </summary>
public sealed class CameraLayerCapturePump : IAsyncDisposable
{
    private readonly PreviewLayerGraph _layers;
    private readonly CameraDeviceHub _hub;
    private readonly ICameraCaptureSourceFactory _factory;
    private readonly object _gate = new();
    private readonly SemaphoreSlim _sync = new(1, 1);
    private readonly Dictionary<string, OpenCamera> _open = new(StringComparer.Ordinal);
    private PrivacyGate _privacy = new();
    private CopyAccounting _copies = new();
    private CancellationTokenSource? _cts;
    private bool _running;
    private bool _disposed;

    public CameraLayerCapturePump(
        PreviewLayerGraph layers,
        CameraDeviceHub hub,
        ICameraCaptureSourceFactory factory)
    {
        _layers = layers ?? throw new ArgumentNullException(nameof(layers));
        _hub = hub ?? throw new ArgumentNullException(nameof(hub));
        _factory = factory ?? throw new ArgumentNullException(nameof(factory));
    }

    public string BackendDescription => _factory.BackendDescription;

    public async Task StartAsync(
        PrivacyGate privacy,
        CopyAccounting copies,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(privacy);
        ArgumentNullException.ThrowIfNull(copies);
        ObjectDisposedException.ThrowIf(_disposed, this);

        await StopAsync().ConfigureAwait(false);

        _privacy = privacy;
        _copies = copies;
        _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _running = true;
        _layers.Changed += OnGraphOrHubChanged;
        _hub.Changed += OnGraphOrHubChanged;
        await SyncAsync().ConfigureAwait(false);
    }

    public async Task StopAsync()
    {
        await _sync.WaitAsync().ConfigureAwait(false);
        try
        {
            List<OpenCamera> closing;
            lock (_gate)
            {
                if (!_running && _open.Count == 0)
                {
                    return;
                }

                _running = false;
                _layers.Changed -= OnGraphOrHubChanged;
                _hub.Changed -= OnGraphOrHubChanged;
                closing = _open.Values.ToList();
                foreach (var item in closing)
                {
                    item.Closed = true;
                }

                _open.Clear();
            }

            try { _cts?.Cancel(); } catch { /* ignore */ }
            foreach (var item in closing)
            {
                await CloseOpenAsync(item).ConfigureAwait(false);
            }

            try { _cts?.Dispose(); } catch { /* ignore */ }
            _cts = null;
        }
        finally
        {
            _sync.Release();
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
        _sync.Dispose();
    }

    private void OnGraphOrHubChanged()
    {
        if (!_running)
        {
            return;
        }

        _ = SyncAsync();
    }

    private async Task SyncAsync()
    {
        await _sync.WaitAsync().ConfigureAwait(false);
        try
        {
            await SyncCoreAsync().ConfigureAwait(false);
        }
        finally
        {
            _sync.Release();
        }
    }

    private async Task SyncCoreAsync()
    {
        if (!_running)
        {
            return;
        }

        var wanted = new Dictionary<string, (PreviewLayer Layer, CameraDeviceInfo Device, CameraCaptureMode Mode)>(
            StringComparer.Ordinal);
        foreach (var layer in _layers.SnapshotVisible())
        {
            if (CameraLayerBinder.KindForLayer(layer.Kind) is null
                || string.IsNullOrWhiteSpace(layer.BoundDeviceId))
            {
                continue;
            }

            var device = _hub.FindById(layer.BoundDeviceId!);
            if (device is null || device.Modes.Count == 0)
            {
                layer.ClearSource();
                continue;
            }

            var mode = device.Modes.FirstOrDefault(m =>
                           string.Equals(m.DisplayLabel, layer.BoundModeLabel, StringComparison.Ordinal))
                       ?? CameraCaptureMode.AutoPick(device.Modes);
            wanted[layer.Id] = (layer, device, mode);
        }

        List<OpenCamera> toClose = new();
        List<(PreviewLayer Layer, CameraDeviceInfo Device, CameraCaptureMode Mode)> toOpen = new();
        lock (_gate)
        {
            foreach (var pair in _open.ToArray())
            {
                if (!wanted.TryGetValue(pair.Key, out var need)
                    || pair.Value.Closed
                    || pair.Value.Source.IsClosed
                    || !string.Equals(pair.Value.DeviceId, need.Device.Id, StringComparison.Ordinal)
                    || pair.Value.Mode.Width != need.Mode.Width
                    || pair.Value.Mode.Height != need.Mode.Height
                    || pair.Value.Mode.FramesPerSecond != need.Mode.FramesPerSecond)
                {
                    pair.Value.Closed = true;
                    toClose.Add(pair.Value);
                    _open.Remove(pair.Key);
                    pair.Value.Layer.ClearSource();
                }
            }

            foreach (var need in wanted.Values)
            {
                if (!_open.ContainsKey(need.Layer.Id))
                {
                    toOpen.Add(need);
                }
            }
        }

        foreach (var item in toClose)
        {
            await CloseOpenAsync(item).ConfigureAwait(false);
        }

        foreach (var need in toOpen)
        {
            await OpenAsync(need.Layer, need.Device, need.Mode).ConfigureAwait(false);
        }
    }

    private async Task OpenAsync(PreviewLayer layer, CameraDeviceInfo device, CameraCaptureMode mode)
    {
        IVideoCaptureSource? source;
        layer.SetCaptureIssue(null);
        try
        {
            source = await Task.Run(() => _factory.TryOpen(device, mode)).ConfigureAwait(false);
        }
        catch (InvalidOperationException ex)
        {
            layer.SetCaptureIssue(ex.Message);
            source = null;
        }
        catch (COMException ex)
        {
            layer.SetCaptureIssue(CameraCaptureError.UserMessage(ex.HResult));
            source = null;
        }
        catch
        {
            layer.SetCaptureIssue("Camera could not be opened. Choose it again or try another camera.");
            source = null;
        }

        if (source is null)
        {
            layer.ClearSource();
            return;
        }

        var queue = new BoundedSampleQueue<VideoFrameSample>(2);
        var linked = CancellationTokenSource.CreateLinkedTokenSource(_cts?.Token ?? CancellationToken.None);
        var open = new OpenCamera(layer, device.Id, mode, source, queue, linked);
        source.SourceClosed += () => OnSourceClosed(open);

        try
        {
            await source.StartAsync(queue, _privacy, _copies, linked.Token).ConfigureAwait(false);
        }
        catch (InvalidOperationException ex)
        {
            await CloseOpenAsync(open).ConfigureAwait(false);
            layer.SetCaptureIssue(ex.Message);
            return;
        }
        catch (COMException ex)
        {
            await CloseOpenAsync(open).ConfigureAwait(false);
            layer.SetCaptureIssue(CameraCaptureError.UserMessage(ex.HResult));
            return;
        }
        catch
        {
            await CloseOpenAsync(open).ConfigureAwait(false);
            layer.SetCaptureIssue("Camera could not be started. Reconnect it or choose another camera, then retry.");
            return;
        }

        open.DrainTask = Task.Run(() => DrainAsync(open), CancellationToken.None);

        OpenCamera? replaced = null;
        var keep = false;
        lock (_gate)
        {
            if (_running && !open.Closed && !source.IsClosed)
            {
                if (_open.TryGetValue(layer.Id, out var existing) && !ReferenceEquals(existing, open))
                {
                    existing.Closed = true;
                    replaced = existing;
                }

                _open[layer.Id] = open;
                keep = true;
            }
        }

        if (replaced is not null)
        {
            await CloseOpenAsync(replaced).ConfigureAwait(false);
        }

        if (!keep)
        {
            await CloseOpenAsync(open).ConfigureAwait(false);
        }
    }

    private void OnSourceClosed(OpenCamera open)
    {
        lock (_gate)
        {
            // CloseOpenAsync marks intentional stops first; do not turn those into disconnects.
            if (open.Closed)
            {
                return;
            }

            open.Closed = true;
            if (_open.TryGetValue(open.Layer.Id, out var current) && ReferenceEquals(current, open))
            {
                _open.Remove(open.Layer.Id);
            }
        }

        const string disconnected = "Camera disconnected. Reconnect it or choose another camera.";
        var message = open.Source.FailureHResult is int hresult
            ? CameraCaptureError.UserMessageOrDefault(hresult, disconnected)
            : disconnected;
        open.Layer.ClearSource();
        open.Layer.SetCaptureIssue(message);

        // A later hub refresh or picker rebind triggers SyncAsync and opens a fresh source.
        // Do not immediately reopen a failed device in an unbounded retry loop.
        _ = CloseOpenAsync(open, preserveCaptureIssue: true);
    }

    private async Task DrainAsync(OpenCamera open)
    {
        var token = open.Cts.Token;
        while (!token.IsCancellationRequested)
        {
            if (open.Queue.TryDequeue(out var sample) && sample is not null)
            {
                try
                {
                    lock (_gate)
                    {
                        // The close handler uses this same lock, so an already-dequeued frame
                        // cannot publish after a disconnect and erase its user-facing issue.
                        if (!open.Closed && _running && _privacy.TryAdmit())
                        {
                            open.Layer.SetSourceBgra(sample.Bgra, sample.Width, sample.Height);
                        }
                    }
                }
                finally
                {
                    sample.Dispose();
                }

                continue;
            }

            try
            {
                await Task.Delay(5, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private Task CloseOpenAsync(OpenCamera open, bool preserveCaptureIssue = false) =>
        Task.Run(() => CloseOpenCoreAsync(open, preserveCaptureIssue));

    private async Task CloseOpenCoreAsync(OpenCamera open, bool preserveCaptureIssue)
    {
        lock (_gate)
        {
            open.Closed = true;
        }

        try { open.Cts.Cancel(); } catch { /* ignore */ }
        try { await open.Source.StopAsync().ConfigureAwait(false); } catch { /* ignore */ }
        if (open.DrainTask is not null)
        {
            try
            {
                await Task.WhenAny(open.DrainTask, Task.Delay(TimeSpan.FromSeconds(2))).ConfigureAwait(false);
            }
            catch
            {
                // Drain shutdown is best-effort and bounded.
            }
        }

        try { await open.Source.DisposeAsync().ConfigureAwait(false); } catch { /* ignore */ }
        open.Queue.Dispose();
        try { open.Cts.Dispose(); } catch { /* ignore */ }
        if (!preserveCaptureIssue)
        {
            open.Layer.ClearSource();
            open.Layer.SetCaptureIssue(null);
        }
    }

    private sealed class OpenCamera
    {
        public OpenCamera(
            PreviewLayer layer,
            string deviceId,
            CameraCaptureMode mode,
            IVideoCaptureSource source,
            BoundedSampleQueue<VideoFrameSample> queue,
            CancellationTokenSource cts)
        {
            Layer = layer;
            DeviceId = deviceId;
            Mode = mode;
            Source = source;
            Queue = queue;
            Cts = cts;
        }

        public PreviewLayer Layer { get; }
        public string DeviceId { get; }
        public CameraCaptureMode Mode { get; }
        public IVideoCaptureSource Source { get; }
        public BoundedSampleQueue<VideoFrameSample> Queue { get; }
        public CancellationTokenSource Cts { get; }
        public Task? DrainTask { get; set; }
        public bool Closed { get; set; }
    }
}
