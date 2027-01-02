namespace PulseCast.App.Capture;

/// <summary>
/// Headphone playback for one capture run. The mix thread only copies audio into a
/// short bounded queue; a separate thread owns the device, so a slow or failing
/// output can neither stall nor change the live mix.
/// </summary>
internal sealed class HeadphoneMonitorSession
{
    private const int QueueCapacity = 10; // 100 ms

    private readonly AudioMixer _mixer;
    private readonly HeadphoneMonitor _monitor;
    private readonly IAudioCaptureSource? _loopback;
    private readonly PrivacyGate _privacy;
    private readonly BoundedSampleQueue<byte[]> _queue = new(QueueCapacity);
    private readonly CancellationTokenSource _cts = new();
    private readonly Thread _thread;

    private IMonitorOutput? _output;
    private bool _needsExclusion;
    private bool _sharedRequested;
    private bool _attempted;
    private string? _attemptedDevice;
    private string? _resolvedDevice;
    private long _nextDefaultCheck;

    public HeadphoneMonitorSession(AudioMixer mixer, IAudioCaptureSource? loopback, PrivacyGate privacy)
    {
        _mixer = mixer;
        _monitor = mixer.Monitor;
        _loopback = loopback;
        _privacy = privacy;
        _thread = new Thread(Run) { IsBackground = true, Name = "PulseCast monitor" };
    }

    internal int DefaultCheckMs { get; init; } = 1000;

    /// <summary>Test seam between reading the two monitor settings.</summary>
    internal Action? BetweenReads { get; init; }

    public void Start() => _thread.Start();

    /// <summary>Called on the mix thread with processed audio. Never modifies its inputs.</summary>
    public void Offer(byte[]? microphone, byte[]? desktop, byte[]? phone = null)
    {
        var mic = _mixer.Microphone.MonitoringEnabled ? microphone : null;
        var desk = _mixer.Desktop.MonitoringEnabled ? desktop : null;
        if (phone is not null && _mixer.Phone.MonitoringEnabled)
        {
            mic = mic is null ? phone : AudioFormatConverter.MixS16Stereo(mic, phone);
        }

        if ((mic is null && desk is null) || _cts.IsCancellationRequested)
        {
            return;
        }

        try
        {
            _queue.TryEnqueue(mic is not null && desk is not null
                ? AudioFormatConverter.MixS16Stereo(mic, desk)
                : (byte[])(mic ?? desk)!.Clone());
        }
        catch (Exception)
        {
            // Monitoring must never fault the live mix.
        }
    }

    public void Clear() => _queue.Flush();

    /// <summary>Signals shutdown without waiting on the device.</summary>
    public void Stop()
    {
        _cts.Cancel();
        _queue.Flush();
        _monitor.SetSessionStatus(null);
    }

    internal bool Join(TimeSpan timeout) => _thread.Join(timeout);

    private void Run()
    {
        var token = _cts.Token;
        try
        {
            while (!token.IsCancellationRequested)
            {
                Tick(token);
                token.WaitHandle.WaitOne(5);
            }
        }
        catch (Exception)
        {
            SetStatus(HeadphoneMonitor.FailedStatus);
        }
        finally
        {
            Close();
            _queue.Flush();
        }
    }

    private void Tick(CancellationToken token)
    {
        // Read the request before the device, so a device chosen before turning on is seen.
        var requested = _monitor.IsRequested;
        BetweenReads?.Invoke();
        if (!requested || _privacy.IsPrivacyOff)
        {
            if (_attempted)
            {
                Close();
                _attempted = false;
            }

            _queue.Flush();
            SetStatus(null);
            return;
        }

        var device = _monitor.DeviceId;
        if (!_attempted || device != _attemptedDevice || DevicesChanged(device))
        {
            Close();
            _attempted = true;
            _attemptedDevice = device;
            _resolvedDevice = null;
            _sharedRequested = false;
            _nextDefaultCheck = Environment.TickCount64 + DefaultCheckMs;
            try
            {
                Open(device, token);
            }
            catch (Exception) when (!token.IsCancellationRequested)
            {
                Fail();
            }

            _queue.Flush();
        }

        if (_output is null)
        {
            _queue.Flush();
            return;
        }

        var exclusion = _loopback as ISelfExcludingLoopback;
        while (_queue.TryDequeue(out var pcm) && pcm is not null)
        {
            if (token.IsCancellationRequested || _privacy.IsPrivacyOff)
            {
                return;
            }

            if (_needsExclusion && exclusion?.IsExcludingSelf != true)
            {
                Fail();
                return;
            }

            bool ok;
            try
            {
                ok = _output.Write(pcm);
            }
            catch (Exception)
            {
                ok = false;
            }

            if (!ok)
            {
                Fail();
                return;
            }
        }
    }

    /// <summary>
    /// Whether to reopen: the default moved, a missing device returned, or a second
    /// output appeared while sharing one. Reopening reruns every feedback check.
    /// </summary>
    private bool DevicesChanged(string? requested)
    {
        var watch = requested is null || _resolvedDevice is null || _sharedRequested;
        if (!watch || Environment.TickCount64 < _nextDefaultCheck)
        {
            return false;
        }

        _nextDefaultCheck = Environment.TickCount64 + DefaultCheckMs;
        var outputs = _monitor.ListDevices();
        var current = HeadphoneMonitor.ChooseDevice(outputs, requested)?.Id;
        if (!string.Equals(current, _resolvedDevice, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return _needsExclusion && _resolvedDevice is not null && !HeadphoneMonitor.IsOnlyOutput(outputs, _resolvedDevice);
    }

    private void Open(string? requested, CancellationToken token)
    {
        var backend = _monitor.Backend;
        var outputs = backend.ListOutputs();
        var device = HeadphoneMonitor.ChooseDevice(outputs, requested);
        if (device is null)
        {
            SetStatus(HeadphoneMonitor.NoDeviceStatus);
            return;
        }

        _resolvedDevice = device.Id;
        if (HeadphoneMonitor.WouldFeedBack(device.Id, _loopback?.Endpoint))
        {
            if (!HeadphoneMonitor.IsOnlyOutput(outputs, device.Id))
            {
                SetStatus(HeadphoneMonitor.NeedsSecondDeviceStatus);
                return;
            }

            // Exclusion must be confirmed before any sound reaches the captured device.
            _sharedRequested = true;
            _needsExclusion = true;
            if (_loopback is not ISelfExcludingLoopback exclusion || !exclusion.SetExcludeSelf(true, token))
            {
                Close();
                SetStatus(HeadphoneMonitor.SharedUnavailableStatus);
                return;
            }

            if (!HeadphoneMonitor.IsOnlyOutput(backend.ListOutputs(), device.Id))
            {
                Close();
                SetStatus(HeadphoneMonitor.NeedsSecondDeviceStatus);
                return;
            }
        }

        if (token.IsCancellationRequested)
        {
            return;
        }

        _output = backend.Open(device.Id);
        if (_output is null)
        {
            Fail();
            return;
        }

        SetStatus($"Playing in {device.Name}.");
    }

    private void Fail()
    {
        Close();
        _queue.Flush();
        SetStatus(HeadphoneMonitor.FailedStatus);
    }

    private void Close()
    {
        try { _output?.Dispose(); } catch (Exception) { /* Device may already be gone. */ }
        _output = null;
        if (_needsExclusion)
        {
            _needsExclusion = false;
            try { (_loopback as ISelfExcludingLoopback)?.SetExcludeSelf(false, CancellationToken.None); }
            catch (Exception) { /* Capture keeps running either way. */ }
        }
    }

    private void SetStatus(string? status)
    {
        if (!_cts.IsCancellationRequested)
        {
            _monitor.SetSessionStatus(status);
        }
    }
}
