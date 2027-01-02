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
    private readonly Dictionary<string, FailedBinding> _failed = new(StringComparer.Ordinal);
    private readonly List<Task> _pendingTeardown = new();
    private PrivacyGate _privacy = new();
    private CopyAccounting _copies = new();
    private CancellationTokenSource? _cts;
    private bool _running;
    private bool _disposed;
    private bool _retryFailed;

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
        _retryFailed = true;
        _privacy.PrivacyOffRequested += OnPrivacyOffRequested;
        _privacy.CaptureEnabled += OnGraphChanged;
        _layers.Changed += OnGraphChanged;
        _hub.Changed += OnHubChanged;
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
                if (!_running && _open.Count == 0 && _pendingTeardown.Count == 0)
                {
                    return;
                }

                _running = false;
                _privacy.PrivacyOffRequested -= OnPrivacyOffRequested;
                _privacy.CaptureEnabled -= OnGraphChanged;
                _layers.Changed -= OnGraphChanged;
                _hub.Changed -= OnHubChanged;
                closing = _open.Values.ToList();
                foreach (var item in closing)
                {
                    item.Closed = true;
                }

                _open.Clear();
                _failed.Clear();
            }

            try { _cts?.Cancel(); } catch { /* ignore */ }
            foreach (var item in closing)
            {
                await CloseOpenAsync(item).ConfigureAwait(false);
            }

            await AwaitPendingTeardownAsync().ConfigureAwait(false);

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

    private void OnGraphChanged()
    {
        if (!_running)
        {
            return;
        }

        _ = SyncAsync();
    }

    private void OnHubChanged()
    {
        if (!_running)
        {
            return;
        }

        lock (_gate)
        {
            _retryFailed = true;
        }

        _ = SyncAsync();
    }

    private void OnPrivacyOffRequested()
    {
        if (!_running)
        {
            return;
        }

        // Release cameras now, even if a sync is busy opening another device,
        // so their indicator lights turn off.
        lock (_gate)
        {
            foreach (var open in _open.Values)
            {
                open.Layer.ClearSource();
                _ = CloseOpenAsync(open);
            }

            _open.Clear();
        }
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

        bool retryFailed;
        Dictionary<string, OpenCamera> openSnapshot;
        lock (_gate)
        {
            retryFailed = _retryFailed;
            _retryFailed = false;
            openSnapshot = new Dictionary<string, OpenCamera>(_open, StringComparer.Ordinal);
        }

        var wanted = new Dictionary<string, (PreviewLayer Layer, CameraDeviceInfo Device, CameraCaptureMode Mode)>(
            StringComparer.Ordinal);
        // Privacy off keeps layers bound but wants no live camera sources.
        foreach (var layer in _layers.SnapshotVisible())
        {
            if (_privacy.IsPrivacyOff
                || CameraLayerBinder.KindForLayer(layer.Kind) is null
                || string.IsNullOrWhiteSpace(layer.BoundDeviceId))
            {
                continue;
            }

            var device = _hub.FindById(layer.BoundDeviceId!);
            if (device is null)
            {
                layer.ClearSource();
                if (string.IsNullOrWhiteSpace(layer.CaptureIssue))
                {
                    layer.SetCaptureIssue("Camera disconnected. Reconnect it or choose another camera.");
                }

                continue;
            }

            if (device.Modes.Count == 0)
            {
                if (openSnapshot.TryGetValue(layer.Id, out var live)
                    && !live.Closed
                    && !live.Source.IsClosed
                    && string.Equals(live.DeviceId, device.Id, StringComparison.Ordinal))
                {
                    wanted[layer.Id] = (layer, device, live.Mode);
                    continue;
                }

                layer.ClearSource();
                if (device.ModeProbeHResult is int probeHr)
                {
                    layer.SetCaptureIssue(CameraCaptureError.UserMessage(probeHr));
                }

                continue;
            }

            var mode = ResolveMode(layer, device);
            wanted[layer.Id] = (layer, device, mode);
        }

        List<OpenCamera> toClose = new();
        List<(PreviewLayer Layer, CameraDeviceInfo Device, CameraCaptureMode Mode, int BindingGeneration)> toOpen = new();
        List<string> missingDeviceLayers = new();
        lock (_gate)
        {
            foreach (var pair in _open.ToArray())
            {
                if (!wanted.TryGetValue(pair.Key, out var need)
                    || pair.Value.Closed
                    || pair.Value.Source.IsClosed
                    || !string.Equals(pair.Value.DeviceId, need.Device.Id, StringComparison.Ordinal)
                    || !string.Equals(pair.Value.Mode.IdentityKey, need.Mode.IdentityKey, StringComparison.Ordinal))
                {
                    pair.Value.Closed = true;
                    toClose.Add(pair.Value);
                    _open.Remove(pair.Key);
                    pair.Value.Layer.ClearSource();
                    if (!wanted.ContainsKey(pair.Key)
                        && pair.Value.Layer.Visible
                        && !string.IsNullOrWhiteSpace(pair.Value.Layer.BoundDeviceId)
                        && _hub.FindById(pair.Value.Layer.BoundDeviceId!) is null)
                    {
                        missingDeviceLayers.Add(pair.Key);
                    }
                }
            }

            foreach (var need in wanted.Values)
            {
                if (_open.ContainsKey(need.Layer.Id))
                {
                    continue;
                }

                if (!retryFailed
                    && _failed.TryGetValue(need.Layer.Id, out var failed)
                    && string.Equals(failed.DeviceId, need.Device.Id, StringComparison.Ordinal)
                    && string.Equals(failed.ModeKey, need.Mode.IdentityKey, StringComparison.Ordinal)
                    && failed.BindingGeneration == need.Layer.BindingGeneration)
                {
                    continue;
                }

                toOpen.Add((need.Layer, need.Device, need.Mode, need.Layer.BindingGeneration));
            }
        }

        foreach (var item in toClose)
        {
            var missingDevice = missingDeviceLayers.Contains(item.Layer.Id);
            await CloseOpenAsync(item, preserveCaptureIssue: missingDevice).ConfigureAwait(false);
            item.Layer.ClearSource();
            if (missingDevice && string.IsNullOrWhiteSpace(item.Layer.CaptureIssue))
            {
                item.Layer.SetCaptureIssue("Camera disconnected. Reconnect it or choose another camera.");
            }
            else if (!missingDevice)
            {
                item.Layer.SetCaptureIssue(null);
            }
        }

        foreach (var need in toOpen)
        {
            await AwaitPendingTeardownAsync().ConfigureAwait(false);
            await OpenAsync(need.Layer, need.Device, need.Mode, need.BindingGeneration).ConfigureAwait(false);
            lock (_gate)
            {
                if (_privacy.IsPrivacyOff)
                {
                    // Released for privacy, not failed; resume may reopen it.
                    _failed.Remove(need.Layer.Id);
                }
                else if (_running && !_open.ContainsKey(need.Layer.Id))
                {
                    _failed[need.Layer.Id] = new FailedBinding(
                        need.Device.Id,
                        need.Mode.IdentityKey,
                        need.BindingGeneration);
                }
                else
                {
                    _failed.Remove(need.Layer.Id);
                }
            }
        }
    }

    private async Task OpenAsync(PreviewLayer layer, CameraDeviceInfo device, CameraCaptureMode mode, int bindingGeneration)
    {
        IVideoCaptureSource? source;
        layer.SetCaptureIssue(null);
        await _hub.AcquireForCapture(device.Id).ConfigureAwait(false);
        if (_privacy.IsPrivacyOff)
        {
            _hub.ReleaseFromCapture(device.Id);
            return;
        }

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
            _hub.ReleaseFromCapture(device.Id);
            layer.ClearSource();
            return;
        }

        var queue = new BoundedSampleQueue<VideoFrameSample>(2);
        var linked = CancellationTokenSource.CreateLinkedTokenSource(_cts?.Token ?? CancellationToken.None);
        var open = new OpenCamera(layer, device.Id, mode, source, queue, linked, bindingGeneration);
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
        Task? existingTeardown = null;
        lock (_gate)
        {
            if (_running && !open.Closed && !source.IsClosed && !_privacy.IsPrivacyOff)
            {
                if (_open.TryGetValue(layer.Id, out var existing) && !ReferenceEquals(existing, open))
                {
                    existing.Closed = true;
                    replaced = existing;
                }

                _open[layer.Id] = open;
                keep = true;
            }
            else if (open.TeardownTask is not null)
            {
                existingTeardown = open.TeardownTask;
            }
        }

        if (replaced is not null)
        {
            await CloseOpenAsync(replaced).ConfigureAwait(false);
        }

        if (!keep)
        {
            if (existingTeardown is not null)
            {
                await existingTeardown.ConfigureAwait(false);
            }
            else
            {
                await CloseOpenAsync(open, preserveCaptureIssue: open.Closed).ConfigureAwait(false);
            }
        }
    }

    private void OnSourceClosed(OpenCamera open)
    {
        var ownsLayer = false;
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
                ownsLayer = true;
            }
            else if (!_open.ContainsKey(open.Layer.Id))
            {
                // SourceClosed can arrive before OpenAsync registers the entry.
                ownsLayer = true;
            }

            if (ownsLayer)
            {
                _failed[open.Layer.Id] = new FailedBinding(
                    open.DeviceId,
                    open.Mode.IdentityKey,
                    open.BindingGeneration);
            }
        }

        if (ownsLayer)
        {
            const string disconnected = "Camera disconnected. Reconnect it or choose another camera.";
            var message = open.Source.FailureHResult is int hresult
                ? CameraCaptureError.UserMessageOrDefault(hresult, disconnected)
                : disconnected;
            lock (_gate)
            {
                if (_open.TryGetValue(open.Layer.Id, out var replacement) && !ReferenceEquals(replacement, open))
                {
                    ownsLayer = false;
                }

                if (ownsLayer)
                {
                    open.Layer.ClearSource();
                    open.Layer.SetCaptureIssue(message);
                }
            }
        }

        // Retry only on hub refresh or a camera/mode rebind. Geometry changes must not reopen.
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

    private Task CloseOpenAsync(OpenCamera open, bool preserveCaptureIssue = false)
    {
        lock (_gate)
        {
            if (preserveCaptureIssue)
            {
                open.PreserveCaptureIssue = true;
            }

            if (open.TeardownTask is not null)
            {
                return open.TeardownTask;
            }

            open.Closed = true;
            var task = Task.Run(() => CloseOpenCoreAsync(open));
            open.TeardownTask = task;
            _pendingTeardown.Add(task);
            _ = task.ContinueWith(
                _ =>
                {
                    lock (_gate)
                    {
                        _pendingTeardown.Remove(task);
                    }
                },
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
            return task;
        }
    }

    private async Task CloseOpenCoreAsync(OpenCamera open)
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
        _hub.ReleaseFromCapture(open.DeviceId);
        if (!open.PreserveCaptureIssue)
        {
            open.Layer.ClearSource();
            open.Layer.SetCaptureIssue(null);
        }
    }

    private async Task AwaitPendingTeardownAsync()
    {
        Task[] pending;
        lock (_gate)
        {
            pending = _pendingTeardown.ToArray();
        }

        foreach (var task in pending)
        {
            try { await task.ConfigureAwait(false); } catch { /* ignore */ }
        }
    }

    private static CameraCaptureMode ResolveMode(PreviewLayer layer, CameraDeviceInfo device)
    {
        if (!string.IsNullOrWhiteSpace(layer.BoundModeKey))
        {
            var exact = device.Modes.FirstOrDefault(m =>
                string.Equals(m.IdentityKey, layer.BoundModeKey, StringComparison.Ordinal));
            if (exact is not null)
            {
                return exact;
            }
        }

        return device.Modes.FirstOrDefault(m =>
                   string.Equals(m.DisplayLabel, layer.BoundModeLabel, StringComparison.Ordinal))
               ?? CameraCaptureMode.AutoPick(device.Modes);
    }

    private sealed record FailedBinding(string DeviceId, string ModeKey, int BindingGeneration);

    private sealed class OpenCamera
    {
        public OpenCamera(
            PreviewLayer layer,
            string deviceId,
            CameraCaptureMode mode,
            IVideoCaptureSource source,
            BoundedSampleQueue<VideoFrameSample> queue,
            CancellationTokenSource cts,
            int bindingGeneration)
        {
            Layer = layer;
            DeviceId = deviceId;
            Mode = mode;
            Source = source;
            Queue = queue;
            Cts = cts;
            BindingGeneration = bindingGeneration;
        }

        public PreviewLayer Layer { get; }
        public string DeviceId { get; }
        public CameraCaptureMode Mode { get; }
        public int BindingGeneration { get; }
        public IVideoCaptureSource Source { get; }
        public BoundedSampleQueue<VideoFrameSample> Queue { get; }
        public CancellationTokenSource Cts { get; }
        public Task? DrainTask { get; set; }
        public Task? TeardownTask { get; set; }
        public bool Closed { get; set; }
        public bool PreserveCaptureIssue { get; set; }
    }
}
