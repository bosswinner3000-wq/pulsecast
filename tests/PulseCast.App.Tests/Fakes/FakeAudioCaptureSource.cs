using PulseCast.App.Capture;

namespace PulseCast.App.Tests.Fakes;

/// <summary>
/// Deterministic stand-in for WASAPI. Emits silent s16 stereo quanta so the
/// mix/pipe path can run without a real microphone or loopback device.
/// </summary>
internal sealed class FakeAudioCaptureSource : IAudioCaptureSource
{
    private readonly TimeSpan _interval;
    private CancellationTokenSource? _cts;
    private Task? _loop;
    private int _generation;
    private int _lost;

    public FakeAudioCaptureSource(AudioEndpointRole role, TimeSpan? interval = null)
    {
        Endpoint = new AudioEndpointInfo(
            role == AudioEndpointRole.Microphone ? "fake-mic" : "fake-loopback",
            role == AudioEndpointRole.Microphone ? "Fake microphone" : "Fake loopback",
            role,
            IsDefault: true);
        _interval = interval ?? TimeSpan.FromMilliseconds(10);
    }

    public AudioEndpointInfo Endpoint { get; }
    public int Generation => Volatile.Read(ref _generation);
    public bool IsLost => Volatile.Read(ref _lost) != 0;
    public int ChunksEmitted { get; private set; }

    public event Action? DeviceLost;

    public Task StartAsync(
        BoundedSampleQueue<AudioChunkSample> sink,
        PrivacyGate privacy,
        CopyAccounting copies,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sink);
        ArgumentNullException.ThrowIfNull(privacy);
        ArgumentNullException.ThrowIfNull(copies);

        Interlocked.Increment(ref _generation);
        _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var token = _cts.Token;
        var generation = Generation;
        _loop = Task.Run(async () =>
        {
            long timestamp = 0;
            while (!token.IsCancellationRequested && !IsLost)
            {
                if (privacy.TryAdmit())
                {
                    var pcm = new byte[CaptureSession.MixQuantumBytes];
                    copies.AddGpuToCpu(pcm.Length);
                    sink.TryEnqueue(new AudioChunkSample(
                        48_000,
                        2,
                        16,
                        timestamp,
                        generation,
                        pcm,
                        pcm.Length));
                    ChunksEmitted++;
                    timestamp += 100_000;
                }

                try
                {
                    await Task.Delay(_interval, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }, CancellationToken.None);

        return Task.CompletedTask;
    }

    public async Task StopAsync()
    {
        try { _cts?.Cancel(); } catch { /* ignore */ }
        if (_loop is not null)
        {
            try
            {
                await Task.WhenAny(_loop, Task.Delay(TimeSpan.FromSeconds(2))).ConfigureAwait(false);
            }
            catch
            {
                // Loop shutdown is bounded so testhost dispose cannot hang.
            }
        }

        _loop = null;
        _cts?.Dispose();
        _cts = null;
    }

    public void LoseDevice()
    {
        if (Interlocked.Exchange(ref _lost, 1) != 0)
        {
            return;
        }

        DeviceLost?.Invoke();
    }

    public async ValueTask DisposeAsync() => await StopAsync().ConfigureAwait(false);
}
