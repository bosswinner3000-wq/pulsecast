namespace PulseCast.App.Capture;

/// <summary>
/// Owns video + mic + loopback sources, bounded queues, privacy, mixing, and generation lifecycle.
/// </summary>
public sealed class CaptureSession : IAsyncDisposable
{
    public const int DefaultVideoQueueCapacity = 3;
    public const int DefaultAudioQueueCapacity = 32;
    /// <summary>Fixed mix quantum (~10 ms at 48 kHz stereo s16).</summary>
    public const int MixQuantumBytes = 48_000 / 100 * 2 * 2;

    private readonly object _gate = new();
    private int _generation;
    private bool _disposed;
    private int _fatal;

    public CaptureSession(
        IVideoCaptureSource? video,
        IAudioCaptureSource? microphone,
        IAudioCaptureSource? loopback,
        int videoQueueCapacity = DefaultVideoQueueCapacity,
        int audioQueueCapacity = DefaultAudioQueueCapacity,
        AudioMixer? mixer = null)
    {
        Video = video;
        Microphone = microphone;
        Loopback = loopback;
        Mixer = mixer ?? new AudioMixer();
        VideoQueue = new BoundedSampleQueue<VideoFrameSample>(videoQueueCapacity);
        MicrophoneQueue = new BoundedSampleQueue<AudioChunkSample>(audioQueueCapacity);
        LoopbackQueue = new BoundedSampleQueue<AudioChunkSample>(audioQueueCapacity);
        MixedAudioQueue = new BoundedSampleQueue<AudioChunkSample>(audioQueueCapacity);
        Privacy = new PrivacyGate();
        Copies = new CopyAccounting();
        Clock = new CaptureMonotonicClock();
        AudioPipeline = new AudioMixPipeline(this);

        if (Video is not null)
        {
            Video.SourceClosed += OnCaptureFault;
        }

        if (Microphone is not null)
        {
            Microphone.DeviceLost += OnCaptureFault;
        }

        if (Loopback is not null)
        {
            Loopback.DeviceLost += OnCaptureFault;
        }
    }

    public IVideoCaptureSource? Video { get; }
    public IAudioCaptureSource? Microphone { get; private set; }
    public IAudioCaptureSource? Loopback { get; private set; }
    /// <summary>Milestone 4.1 slim mixer shared with the UI strip.</summary>
    public AudioMixer Mixer { get; }
    public BoundedSampleQueue<VideoFrameSample> VideoQueue { get; }
    public BoundedSampleQueue<AudioChunkSample> MicrophoneQueue { get; }
    public BoundedSampleQueue<AudioChunkSample> LoopbackQueue { get; }
    public BoundedSampleQueue<AudioChunkSample> MixedAudioQueue { get; }
    public PrivacyGate Privacy { get; }
    public CopyAccounting Copies { get; }
    public CaptureMonotonicClock Clock { get; }
    internal AudioMixPipeline AudioPipeline { get; }
    /// <summary>Only real capture opens a playback device for monitoring.</summary>
    internal bool MonitorPlaybackEnabled { get; set; }
    /// <summary>
    /// Set for real capture: a missing sound device is reported, and the mix clock keeps
    /// feeding the encoder even when no sound device exists.
    /// </summary>
    internal bool RealAudioDevices { get; set; }
    /// <summary>Plain notice about sound devices this PC lacks, or null.</summary>
    internal string? MissingAudioNotice => !RealAudioDevices ? null : (Microphone is null, Loopback is null) switch
    {
        (true, true) => "No microphone or sound output found, so PulseCast started without them.",
        (true, false) => "No microphone found, so PulseCast started without one.",
        (false, true) => "No sound output found, so PulseCast started without computer sound.",
        _ => null
    };
    /// <summary>Browser phone feed whose microphone joins the mix. Set before start.</summary>
    internal Phone.PhoneCameraFeed? PhoneAudio { get; set; }
    /// <summary>Replaces <see cref="Clock"/> for phone audio arrival times in tests.</summary>
    internal Func<long>? PhoneAudioClock { get; set; }
    public int Generation => Volatile.Read(ref _generation);
    public bool HasFatalFault => Volatile.Read(ref _fatal) != 0;

    public string? LastFailure { get; private set; }

    public event Action? CaptureFaulted;

    private CancellationTokenSource? _mixCts;
    private Task? _mixTask;

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        LastFailure = null;
        Interlocked.Exchange(ref _fatal, 0);
        Copies.Reset();
        Privacy.EnableCapture();
        var generation = Interlocked.Increment(ref _generation);

        VideoQueue.Flush();
        MicrophoneQueue.Flush();
        LoopbackQueue.Flush();
        MixedAudioQueue.Flush();

        if (Video is not null)
        {
            await Video.StartAsync(VideoQueue, Privacy, Copies, cancellationToken).ConfigureAwait(false);
        }

        await StartAudioAsync(generation, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Starts video only, for the preview before going live. Sound stays off.</summary>
    internal async Task StartPreviewAsync()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Interlocked.Increment(ref _generation);
        VideoQueue.Flush();
        if (Video is not null)
        {
            await Video.StartAsync(VideoQueue, Privacy, Copies, CancellationToken.None).ConfigureAwait(false);
        }
    }

    /// <summary>Swaps in the sound devices chosen at Go live. Call before <see cref="ContinueFromPreviewAsync"/>.</summary>
    internal async Task ReplaceAudioAsync(IAudioCaptureSource? microphone, IAudioCaptureSource? loopback)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        foreach (var old in new[] { Microphone, Loopback })
        {
            if (old is null) continue;
            old.DeviceLost -= OnCaptureFault;
            await old.DisposeAsync().ConfigureAwait(false);
        }

        Microphone = microphone;
        Loopback = loopback;
        if (Microphone is not null) Microphone.DeviceLost += OnCaptureFault;
        if (Loopback is not null) Loopback.DeviceLost += OnCaptureFault;
    }

    /// <summary>
    /// Adds sound to a session whose video is already running. Unlike <see cref="StartAsync"/>,
    /// this never re-enables capture, so a privacy off during the handover holds.
    /// </summary>
    internal async Task ContinueFromPreviewAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Copies.Reset();
        MicrophoneQueue.Flush();
        LoopbackQueue.Flush();
        MixedAudioQueue.Flush();
        await StartAudioAsync(Generation, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The output-less pump that keeps the preview moving until FFmpeg connects.</summary>
    internal CapturePipeBridge? PreviewPump { get; set; }

    /// <summary>Newest screen frame from the preview or a replaced bridge, so a static screen is not blank.</summary>
    internal HeldScreenFrame? HeldScreen { get; set; }

    private async Task StartAudioAsync(int generation, CancellationToken cancellationToken)
    {
        if (Microphone is not null)
        {
            await Microphone.StartAsync(MicrophoneQueue, Privacy, Copies, cancellationToken).ConfigureAwait(false);
        }

        if (Loopback is not null)
        {
            await Loopback.StartAsync(LoopbackQueue, Privacy, Copies, cancellationToken).ConfigureAwait(false);
        }

        _mixCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var mixToken = _mixCts.Token;
        AudioPipeline.Start(generation, Clock.Timestamp100Ns());
        // A dedicated thread keeps the mix clock moving when the thread pool is busy.
        _mixTask = Task.Factory.StartNew(
            () => MixLoop(generation, mixToken),
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);
    }

    public void PrivacyOff()
    {
        Privacy.PrivacyOff(VideoQueue, MicrophoneQueue, LoopbackQueue);
        HeldScreen = null;
        AudioPipeline.Clear();
        MixedAudioQueue.Flush();
        Mixer.ResetMeters();
    }

    public async Task StopAsync()
    {
        Interlocked.Increment(ref _generation);
        HeldScreen = null;
        PrivacyOff();
        AudioPipeline.Stop();
        try { _mixCts?.Cancel(); } catch { /* ignore */ }

        if (Video is not null) await Video.StopAsync().ConfigureAwait(false);
        if (Microphone is not null) await Microphone.StopAsync().ConfigureAwait(false);
        if (Loopback is not null) await Loopback.StopAsync().ConfigureAwait(false);

        if (_mixTask is not null)
        {
            try
            {
                await Task.WhenAny(_mixTask, Task.Delay(TimeSpan.FromSeconds(2))).ConfigureAwait(false);
            }
            catch
            {
                // Mix shutdown is bounded so testhost dispose cannot hang.
            }
        }

        _mixCts?.Dispose();
        _mixCts = null;
        _mixTask = null;
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (Video is not null) Video.SourceClosed -= OnCaptureFault;
        if (Microphone is not null) Microphone.DeviceLost -= OnCaptureFault;
        if (Loopback is not null) Loopback.DeviceLost -= OnCaptureFault;
        await StopAsync().ConfigureAwait(false);
        VideoQueue.Dispose();
        MicrophoneQueue.Dispose();
        LoopbackQueue.Dispose();
        MixedAudioQueue.Dispose();
        if (Video is not null) await Video.DisposeAsync().ConfigureAwait(false);
        if (Microphone is not null) await Microphone.DisposeAsync().ConfigureAwait(false);
        if (Loopback is not null) await Loopback.DisposeAsync().ConfigureAwait(false);
    }

    private void OnCaptureFault()
    {
        if (Interlocked.Exchange(ref _fatal, 1) != 0)
        {
            return;
        }

        LastFailure = "Capture source closed or audio device lost.";
        PrivacyOff();
        CaptureFaulted?.Invoke();
    }

    private void MixLoop(int generation, CancellationToken token)
    {
        while (!token.IsCancellationRequested && Volatile.Read(ref _generation) == generation)
        {
            if (HasFatalFault)
            {
                break;
            }

            AudioPipeline.Step(generation, Clock.Timestamp100Ns());
            WaitForMixTick(token, 5);
        }
    }

    private static void WaitForMixTick(CancellationToken token, int milliseconds)
    {
        try
        {
            token.WaitHandle.WaitOne(milliseconds);
        }
        catch (ObjectDisposedException)
        {
            // StopAsync may dispose the mix CTS after a bounded wait.
        }
    }
}
