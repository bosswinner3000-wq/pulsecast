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
    public IAudioCaptureSource? Microphone { get; }
    public IAudioCaptureSource? Loopback { get; }
    /// <summary>Milestone 4.1 slim mixer shared with the UI strip.</summary>
    public AudioMixer Mixer { get; }
    public BoundedSampleQueue<VideoFrameSample> VideoQueue { get; }
    public BoundedSampleQueue<AudioChunkSample> MicrophoneQueue { get; }
    public BoundedSampleQueue<AudioChunkSample> LoopbackQueue { get; }
    public BoundedSampleQueue<AudioChunkSample> MixedAudioQueue { get; }
    public PrivacyGate Privacy { get; }
    public CopyAccounting Copies { get; }
    public CaptureMonotonicClock Clock { get; }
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

        if (Microphone is not null)
        {
            await Microphone.StartAsync(MicrophoneQueue, Privacy, Copies, cancellationToken).ConfigureAwait(false);
        }

        if (Loopback is not null)
        {
            await Loopback.StartAsync(LoopbackQueue, Privacy, Copies, cancellationToken).ConfigureAwait(false);
        }

        _mixCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _mixTask = Task.Run(() => MixLoop(generation, _mixCts.Token), CancellationToken.None);
    }

    public void PrivacyOff()
    {
        Privacy.PrivacyOff(VideoQueue, MicrophoneQueue, LoopbackQueue);
        MixedAudioQueue.Flush();
        Mixer.ResetMeters();
    }

    public async Task StopAsync()
    {
        Interlocked.Increment(ref _generation);
        PrivacyOff();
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
        var micCarry = Array.Empty<byte>();
        var loopCarry = Array.Empty<byte>();

        while (!token.IsCancellationRequested && Volatile.Read(ref _generation) == generation)
        {
            if (HasFatalFault)
            {
                break;
            }

            if (!Privacy.TryAdmit())
            {
                MixedAudioQueue.Flush();
                micCarry = Array.Empty<byte>();
                loopCarry = Array.Empty<byte>();
                // PrivacyOff resets meters, but an in-flight mix quantum can republish a
                // peak after that reset. Keep meters at zero for the rest of privacy-off.
                Mixer.ResetMeters();
                WaitForMixTick(token, 10);
                continue;
            }

            micCarry = AppendDequeued(MicrophoneQueue, micCarry);
            loopCarry = AppendDequeued(LoopbackQueue, loopCarry);

            var haveMic = Microphone is not null;
            var haveLoop = Loopback is not null;

            while (true)
            {
                var micHasQuantum = haveMic && micCarry.Length >= MixQuantumBytes;
                var loopHasQuantum = haveLoop && loopCarry.Length >= MixQuantumBytes;
                // Emit when at least one present source has a quantum. A missing mic or
                // desktop device must not count as ready, or TakeQuantum would pad empty
                // carry into a silence flood. When both sources exist, TakeQuantum still
                // pads a quiet peer so idle WASAPI loopback cannot stall mic audio.
                if (!micHasQuantum && !loopHasQuantum)
                {
                    break;
                }

                byte[] quantum;
                if (haveMic && haveLoop)
                {
                    var micSlice = TakeQuantum(ref micCarry);
                    var loopSlice = TakeQuantum(ref loopCarry);
                    Mixer.ProcessAlignedPair(micSlice, loopSlice);
                    quantum = AudioFormatConverter.MixS16Stereo(micSlice, loopSlice);
                    Copies.AddCpuFormatConversion(quantum.Length);
                }
                else if (haveMic)
                {
                    quantum = TakeQuantum(ref micCarry);
                    Mixer.ProcessAlignedSolo(AudioMixerChannelId.Microphone, quantum);
                }
                else if (haveLoop)
                {
                    quantum = TakeQuantum(ref loopCarry);
                    Mixer.ProcessAlignedSolo(AudioMixerChannelId.Desktop, quantum);
                }
                else
                {
                    break;
                }

                var chunk = new AudioChunkSample(
                    AudioFormatConverter.TargetSampleRate,
                    AudioFormatConverter.TargetChannels,
                    16,
                    Clock.Timestamp100Ns(),
                    generation,
                    quantum,
                    quantum.Length);

                if (Privacy.IsPrivacyOff)
                {
                    chunk.Dispose();
                    Mixer.ResetMeters();
                    break;
                }

                var before = MixedAudioQueue.DroppedCount;
                MixedAudioQueue.TryEnqueue(chunk);
                if (MixedAudioQueue.DroppedCount > before)
                {
                    Copies.AddDroppedAudio();
                }
            }

            WaitForMixTick(token, 2);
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

    private static byte[] AppendDequeued(BoundedSampleQueue<AudioChunkSample> queue, byte[] carry)
    {
        while (queue.TryDequeue(out var sample) && sample is not null)
        {
            try
            {
                var combined = new byte[carry.Length + sample.ByteLength];
                Buffer.BlockCopy(carry, 0, combined, 0, carry.Length);
                sample.Pcm.CopyTo(combined.AsSpan(carry.Length));
                carry = combined;
            }
            finally
            {
                sample.Dispose();
            }
        }

        return carry;
    }

    private static byte[] TakeQuantum(ref byte[] carry)
    {
        if (carry.Length >= MixQuantumBytes)
        {
            var slice = new byte[MixQuantumBytes];
            Buffer.BlockCopy(carry, 0, slice, 0, MixQuantumBytes);
            var rest = new byte[carry.Length - MixQuantumBytes];
            Buffer.BlockCopy(carry, MixQuantumBytes, rest, 0, rest.Length);
            carry = rest;
            return slice;
        }

        // Pad short quantum with silence to keep timeline continuous.
        var padded = new byte[MixQuantumBytes];
        Buffer.BlockCopy(carry, 0, padded, 0, carry.Length);
        carry = Array.Empty<byte>();
        return padded;
    }
}
