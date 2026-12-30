using PulseCast.App.Capture;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Milestone 4.1 — plain mixer: level, mute, optional monitoring, filters off until asked.</summary>
public class AudioMixerTests
{
    [Fact]
    public void Defaults_UsePlainNames_FullLevel_Unmuted_FiltersOff()
    {
        var mixer = new AudioMixer();

        Assert.Equal("Microphone", mixer.Microphone.PlainName);
        Assert.Equal("Desktop audio", mixer.Desktop.PlainName);
        Assert.Equal(1f, mixer.Microphone.Level);
        Assert.Equal(1f, mixer.Desktop.Level);
        Assert.False(mixer.Microphone.IsMuted);
        Assert.False(mixer.Desktop.IsMuted);
        Assert.False(mixer.Microphone.MonitoringEnabled);
        Assert.False(mixer.Desktop.MonitoringEnabled);
        Assert.False(mixer.Microphone.NoiseReductionEnabled);
        Assert.False(mixer.Microphone.EqEnabled);
        Assert.False(mixer.Microphone.CompressorEnabled);
        Assert.False(mixer.Desktop.NoiseReductionEnabled);
        Assert.False(mixer.Desktop.EqEnabled);
        Assert.False(mixer.Desktop.CompressorEnabled);
        Assert.Contains("later", mixer.MultiSourceRoutingHonesty, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("not wired", mixer.MonitoringHonesty, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("zero", mixer.MeterHonesty, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("stop", mixer.MeterHonesty, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void PeakLevel_ConcurrentReadsDuringProcess_KeepLivePeak()
    {
        var mixer = new AudioMixer();
        var pcm = ToneS16Stereo(amplitude: 12_000, frames: 16);
        mixer.ProcessChannel(AudioMixerChannelId.Microphone, pcm);
        Assert.True(mixer.Microphone.PeakLevel > 0);

        var cleared = 0;
        Parallel.For(0, 400, _ =>
        {
            var copy = ToneS16Stereo(amplitude: 12_000, frames: 16);
            mixer.ProcessChannel(AudioMixerChannelId.Microphone, copy);
            if (mixer.Microphone.PeakLevel <= 0f)
            {
                Interlocked.Increment(ref cleared);
            }
        });

        Assert.Equal(0, cleared);
        Assert.True(mixer.Microphone.PeakLevel > 0);
    }

    [Fact]
    public void PeakLevel_StartsAtZero_AndDropsToZeroAfterChunksStop()
    {
        var mixer = new AudioMixer();
        Assert.Equal(0f, mixer.Microphone.PeakLevel);

        var pcm = ToneS16Stereo(amplitude: 12_000, frames: 8);
        mixer.ProcessChannel(AudioMixerChannelId.Microphone, pcm);
        Assert.True(mixer.Microphone.PeakLevel > 0);

        Thread.Sleep(AudioMixerChannel.MeterIdleDropMs + 80);
        Assert.Equal(0f, mixer.Microphone.PeakLevel);
        Assert.Equal(0f, mixer.Desktop.PeakLevel);
    }

    [Fact]
    public void Mute_SilencesChannel_WithoutChangingLevel()
    {
        var mixer = new AudioMixer();
        mixer.Microphone.Level = 0.8f;
        mixer.Microphone.IsMuted = true;

        var pcm = ToneS16Stereo(amplitude: 8000, frames: 8);
        mixer.ProcessChannel(AudioMixerChannelId.Microphone, pcm);

        Assert.True(AllZero(pcm));
        Assert.Equal(0.8f, mixer.Microphone.Level);
        Assert.Equal(0f, mixer.Microphone.PeakLevel);
    }

    [Fact]
    public void Level_ScalesAmplitude()
    {
        var mixer = new AudioMixer();
        mixer.Microphone.Level = 0.5f;

        var pcm = ToneS16Stereo(amplitude: 10_000, frames: 4);
        mixer.ProcessChannel(AudioMixerChannelId.Microphone, pcm);

        Assert.Equal(5000, BitConverter.ToInt16(pcm, 0));
        Assert.Equal(5000, BitConverter.ToInt16(pcm, 2));
        Assert.InRange(mixer.Microphone.PeakLevel, 0.14f, 0.20f);
    }

    [Fact]
    public void Monitoring_DefaultsOff_AndCanEnablePerSource()
    {
        var mixer = new AudioMixer();
        Assert.False(mixer.Microphone.MonitoringEnabled);
        mixer.Microphone.MonitoringEnabled = true;
        Assert.True(mixer.Microphone.MonitoringEnabled);
        Assert.False(mixer.Desktop.MonitoringEnabled);
        Assert.Contains("not wired", mixer.MonitoringHonesty, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("does not play", mixer.MonitoringHonesty, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Monitoring_DoesNotChangeProcessedProgramAudio()
    {
        var mixer = new AudioMixer();
        var pcm = ToneS16Stereo(amplitude: 6000, frames: 8);
        var untouched = pcm.ToArray();
        mixer.Microphone.MonitoringEnabled = true;
        mixer.ProcessChannel(AudioMixerChannelId.Microphone, pcm);
        Assert.Equal(untouched, pcm);
    }

    [Fact]
    public void Level_ClampsOutOfRangeAndNonFiniteValues()
    {
        var mixer = new AudioMixer();
        mixer.Microphone.Level = 1.8f;
        Assert.Equal(1f, mixer.Microphone.Level);
        mixer.Microphone.Level = -0.4f;
        Assert.Equal(0f, mixer.Microphone.Level);
        mixer.Desktop.Level = float.NaN;
        Assert.Equal(0f, mixer.Desktop.Level);
        mixer.Desktop.Level = float.PositiveInfinity;
        Assert.Equal(0f, mixer.Desktop.Level);
    }

    [Fact]
    public void ZeroLevel_SilencesChannel()
    {
        var mixer = new AudioMixer();
        mixer.Desktop.Level = 0f;
        var pcm = ToneS16Stereo(amplitude: 9000, frames: 8);
        mixer.ProcessChannel(AudioMixerChannelId.Desktop, pcm);
        Assert.True(AllZero(pcm));
        Assert.Equal(0f, mixer.Desktop.PeakLevel);
    }

    [Fact]
    public void Unmute_RestoresPriorLevel()
    {
        var mixer = new AudioMixer();
        mixer.Microphone.Level = 0.4f;
        mixer.Microphone.IsMuted = true;
        var muted = ToneS16Stereo(amplitude: 10_000, frames: 4);
        mixer.ProcessChannel(AudioMixerChannelId.Microphone, muted);
        Assert.True(AllZero(muted));

        mixer.Microphone.IsMuted = false;
        var restored = ToneS16Stereo(amplitude: 10_000, frames: 4);
        mixer.ProcessChannel(AudioMixerChannelId.Microphone, restored);
        Assert.Equal(4000, BitConverter.ToInt16(restored, 0));
        Assert.Equal(0.4f, mixer.Microphone.Level);
    }

    [Fact]
    public void Mute_WhileMonitoring_StillSilencesProgramAudio()
    {
        var mixer = new AudioMixer();
        mixer.Microphone.Level = 0.7f;
        mixer.Microphone.MonitoringEnabled = true;
        mixer.Microphone.IsMuted = true;
        var pcm = ToneS16Stereo(amplitude: 8000, frames: 8);
        mixer.ProcessChannel(AudioMixerChannelId.Microphone, pcm);
        Assert.True(AllZero(pcm));
        Assert.True(mixer.Microphone.MonitoringEnabled);
        Assert.Equal(0.7f, mixer.Microphone.Level);
    }

    [Fact]
    public void Desktop_LevelAndMute_AffectDesktopChannel()
    {
        var mixer = new AudioMixer();
        mixer.Desktop.Level = 0.5f;
        var pcm = ToneS16Stereo(amplitude: 10_000, frames: 4);
        mixer.ProcessChannel(AudioMixerChannelId.Desktop, pcm);
        Assert.Equal(5000, BitConverter.ToInt16(pcm, 0));

        mixer.Desktop.IsMuted = true;
        var muted = ToneS16Stereo(amplitude: 10_000, frames: 4);
        mixer.ProcessChannel(AudioMixerChannelId.Desktop, muted);
        Assert.True(AllZero(muted));
        Assert.Equal(0.5f, mixer.Desktop.Level);
    }

    [Fact]
    public void ResetMeters_DoesNotClearLevelMuteOrMonitoring()
    {
        var mixer = new AudioMixer();
        mixer.Microphone.Level = 0.3f;
        mixer.Microphone.IsMuted = true;
        mixer.Microphone.MonitoringEnabled = true;
        mixer.Desktop.Level = 0.6f;
        var pcm = ToneS16Stereo(amplitude: 12_000, frames: 4);
        mixer.ProcessChannel(AudioMixerChannelId.Desktop, pcm);
        Assert.True(mixer.Desktop.PeakLevel > 0);

        mixer.ResetMeters();
        Assert.Equal(0f, mixer.Desktop.PeakLevel);
        Assert.Equal(0.3f, mixer.Microphone.Level);
        Assert.True(mixer.Microphone.IsMuted);
        Assert.True(mixer.Microphone.MonitoringEnabled);
        Assert.Equal(0.6f, mixer.Desktop.Level);
    }

    [Fact]
    public void ProcessChannel_EmptyOrShortBuffer_IsSafe()
    {
        var mixer = new AudioMixer();
        mixer.ProcessChannel(AudioMixerChannelId.Microphone, Span<byte>.Empty);
        mixer.ProcessChannel(AudioMixerChannelId.Desktop, new byte[1]);
        Assert.Equal(0f, mixer.Microphone.PeakLevel);
    }

    [Fact]
    public void ConcurrentLevelMuteAndProcess_DoesNotThrow()
    {
        var mixer = new AudioMixer();
        var fault = 0;
        Parallel.For(0, 200, i =>
        {
            try
            {
                mixer.Microphone.Level = (i % 101) / 100f;
                mixer.Microphone.IsMuted = i % 7 == 0;
                mixer.Microphone.MonitoringEnabled = i % 5 == 0;
                var pcm = ToneS16Stereo(amplitude: 4000, frames: 16);
                mixer.ProcessChannel(AudioMixerChannelId.Microphone, pcm);
                if (i % 11 == 0)
                {
                    mixer.ResetMeters();
                }
            }
            catch
            {
                Interlocked.Increment(ref fault);
            }
        });

        Assert.Equal(0, fault);
        Assert.InRange(mixer.Microphone.Level, 0f, 1f);
    }

    [Fact]
    public void NoiseReduction_OffByDefault_GatesQuietNoiseWhenEnabled()
    {
        var mixer = new AudioMixer();
        var quiet = ToneS16Stereo(amplitude: 40, frames: 16);
        var copy = quiet.ToArray();
        mixer.ProcessChannel(AudioMixerChannelId.Microphone, quiet);
        Assert.Equal(copy, quiet);

        mixer.Microphone.NoiseReductionEnabled = true;
        mixer.ProcessChannel(AudioMixerChannelId.Microphone, quiet);
        Assert.True(AllZero(quiet));
    }

    [Fact]
    public void Eq_OffByDefault_ChangesSignalWhenEnabled()
    {
        var mixer = new AudioMixer();
        var pcm = ToneS16Stereo(amplitude: 4000, frames: 64);
        var untouched = pcm.ToArray();
        mixer.ProcessChannel(AudioMixerChannelId.Desktop, pcm);
        Assert.Equal(untouched, pcm);

        mixer.Desktop.EqEnabled = true;
        mixer.ProcessChannel(AudioMixerChannelId.Desktop, pcm);
        Assert.NotEqual(untouched, pcm);
        Assert.False(AllZero(pcm));
    }

    [Fact]
    public void Compressor_OffByDefault_ReducesPeaksWhenEnabled()
    {
        var mixer = new AudioMixer();
        var pcm = ToneS16Stereo(amplitude: 28_000, frames: 32);
        var peakBefore = MaxAbs(pcm);
        mixer.Desktop.CompressorEnabled = true;
        mixer.ProcessChannel(AudioMixerChannelId.Desktop, pcm);
        var peakAfter = MaxAbs(pcm);
        Assert.True(peakAfter < peakBefore);
        Assert.True(peakAfter > 0);
    }

    [Fact]
    public void ResetMeters_ClearsPeaks_AfterPrivacyStyleFlush()
    {
        var mixer = new AudioMixer();
        var pcm = ToneS16Stereo(amplitude: 12_000, frames: 4);
        mixer.ProcessChannel(AudioMixerChannelId.Microphone, pcm);
        Assert.True(mixer.Microphone.PeakLevel > 0);

        mixer.ResetMeters();
        Assert.Equal(0f, mixer.Microphone.PeakLevel);
        Assert.Equal(0f, mixer.Desktop.PeakLevel);
    }

    [Fact]
    public async Task CaptureSession_AppliesMixer_BeforeMix_AndFlushesMetersOnPrivacyOff()
    {
        var mixer = new AudioMixer();
        mixer.Microphone.IsMuted = true;
        mixer.Desktop.Level = 1f;
        await using var mic = new ToneAudioSource(AudioEndpointRole.Microphone, amplitude: 4000);
        await using var loop = new ToneAudioSource(AudioEndpointRole.Loopback, amplitude: 2000);
        await using var session = new CaptureSession(
            video: null,
            microphone: mic,
            loopback: loop,
            mixer: mixer);

        await session.StartAsync();
        await WaitForToneChunksAsync(mic, loop);
        var mixed = await DequeueMixedAsync(session, firstSample: 2000);
        Assert.InRange(BitConverter.ToInt16(mixed, 0), 1990, 2010);
        // Mix can pad a late desktop quantum with silence and briefly zero the meter.
        // Wait for the next live desktop chunk instead of sampling that gap.
        await WaitForPeakAsync(() => mixer.Desktop.PeakLevel > 0);
        Assert.Equal(0f, mixer.Microphone.PeakLevel);

        session.PrivacyOff();
        Assert.Equal(0f, mixer.Microphone.PeakLevel);
        Assert.Equal(0f, mixer.Desktop.PeakLevel);
        var flushDeadline = DateTime.UtcNow.AddSeconds(1);
        while (DateTime.UtcNow < flushDeadline && session.MixedAudioQueue.Count > 0)
        {
            await Task.Delay(10);
        }

        Assert.Equal(0, session.MixedAudioQueue.Count);
        Assert.True(mixer.Microphone.IsMuted);
        Assert.Equal(1f, mixer.Desktop.Level);

        await session.StopAsync();
        Assert.True(mixer.Microphone.IsMuted);
        Assert.Equal(1f, mixer.Desktop.Level);
    }

    [Fact]
    public async Task CaptureSession_MissingMicrophone_StillMixesDesktopThroughMixer()
    {
        var mixer = new AudioMixer();
        mixer.Desktop.Level = 0.5f;
        await using var loop = new ToneAudioSource(AudioEndpointRole.Loopback, amplitude: 8000);
        await using var session = new CaptureSession(
            video: null,
            microphone: null,
            loopback: loop,
            mixer: mixer);

        await session.StartAsync();
        await WaitForToneChunksAsync(loop);
        var mixed = await DequeueMixedAsync(session, firstSample: 4000);
        Assert.InRange(BitConverter.ToInt16(mixed, 0), 3990, 4010);
        await session.StopAsync();
    }

    [Fact]
    public async Task CaptureSession_MissingMicrophone_DoesNotFloodSilenceBeforeDesktopAudio()
    {
        var mixer = new AudioMixer();
        await using var loop = new ToneAudioSource(
            AudioEndpointRole.Loopback,
            amplitude: 8000,
            firstChunkDelay: TimeSpan.FromMilliseconds(250));
        await using var session = new CaptureSession(
            video: null,
            microphone: null,
            loopback: loop,
            mixer: mixer);

        await session.StartAsync();
        // While desktop audio has not emitted, the mixer must not enqueue silence.
        // Poll until the first real chunk so a loaded CI runner cannot miss the window.
        var waitDeadline = DateTime.UtcNow.AddSeconds(2);
        var sawPreChunkWindow = false;
        while (loop.ChunksEmitted == 0)
        {
            Assert.True(DateTime.UtcNow < waitDeadline, "Desktop source did not emit in time.");
            sawPreChunkWindow = true;
            Assert.Equal(0, session.MixedAudioQueue.Count);
            await Task.Delay(5);
        }

        Assert.True(sawPreChunkWindow, "Desktop source emitted before the pre-chunk silence window could be observed.");

        await WaitForToneChunksAsync(loop);
        var mixed = await DequeueMixedAsync(session, firstSample: 8000);
        Assert.InRange(BitConverter.ToInt16(mixed, 0), 7990, 8010);
        await session.StopAsync();
    }

    [Fact]
    public async Task CaptureSession_Stop_DoesNotResetMixerControls()
    {
        var mixer = new AudioMixer();
        mixer.Microphone.Level = 0.25f;
        mixer.Desktop.IsMuted = true;
        mixer.Desktop.MonitoringEnabled = true;
        await using var session = new CaptureSession(
            video: null,
            microphone: new ToneAudioSource(AudioEndpointRole.Microphone, amplitude: 3000),
            loopback: new ToneAudioSource(AudioEndpointRole.Loopback, amplitude: 3000),
            mixer: mixer);

        await session.StartAsync();
        await WaitForToneChunksAsync(
            (ToneAudioSource)session.Microphone!,
            (ToneAudioSource)session.Loopback!);
        await DequeueMixedAsync(session);
        await session.StopAsync();

        Assert.Equal(0.25f, mixer.Microphone.Level);
        Assert.True(mixer.Desktop.IsMuted);
        Assert.True(mixer.Desktop.MonitoringEnabled);
        Assert.Equal(0f, mixer.Microphone.PeakLevel);
        Assert.Equal(0f, mixer.Desktop.PeakLevel);
    }

    private static async Task WaitForPeakAsync(Func<bool> ready)
    {
        var deadline = DateTime.UtcNow.AddSeconds(2);
        while (DateTime.UtcNow < deadline)
        {
            if (ready())
            {
                return;
            }

            await Task.Delay(10);
        }

        Assert.True(ready(), "Desktop peak meter stayed at zero after mixed audio arrived.");
    }

    private static async Task WaitForToneChunksAsync(params ToneAudioSource[] sources)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < deadline)
        {
            if (sources.All(source => source.ChunksEmitted > 0))
            {
                return;
            }

            await Task.Delay(10);
        }

        throw new TimeoutException("Tone sources emitted no chunks before the wait deadline.");
    }

    private static async Task<byte[]> DequeueMixedAsync(CaptureSession session, short? firstSample = null)
    {
        var deadline = DateTime.UtcNow.AddSeconds(8);
        while (DateTime.UtcNow < deadline)
        {
            if (session.MixedAudioQueue.TryDequeue(out var sample) && sample is not null)
            {
                try
                {
                    var pcm = sample.Pcm.ToArray();
                    if (firstSample is null
                        || (pcm.Length >= 2 && Math.Abs(BitConverter.ToInt16(pcm, 0) - firstSample.Value) <= 10))
                    {
                        return pcm;
                    }
                }
                finally
                {
                    sample.Dispose();
                }
            }

            await Task.Delay(10);
        }

        throw new TimeoutException("Mixer produced no matching mixed audio quantum before the wait deadline.");
    }

    private static byte[] ToneS16Stereo(short amplitude, int frames)
    {
        var pcm = new byte[frames * 4];
        for (var i = 0; i < frames; i++)
        {
            BitConverter.TryWriteBytes(pcm.AsSpan(i * 4, 2), amplitude);
            BitConverter.TryWriteBytes(pcm.AsSpan(i * 4 + 2, 2), amplitude);
        }

        return pcm;
    }

    private static bool AllZero(ReadOnlySpan<byte> pcm)
    {
        foreach (var b in pcm)
        {
            if (b != 0) return false;
        }

        return true;
    }

    private static int MaxAbs(ReadOnlySpan<byte> pcm)
    {
        var max = 0;
        for (var i = 0; i + 1 < pcm.Length; i += 2)
        {
            max = Math.Max(max, Math.Abs((int)BitConverter.ToInt16(pcm.Slice(i, 2))));
        }

        return max;
    }

    private sealed class ToneAudioSource : IAudioCaptureSource
    {
        private readonly short _amplitude;
        private CancellationTokenSource? _cts;
        private Task? _loop;
        private int _generation;

        private readonly TimeSpan _firstChunkDelay;

        public ToneAudioSource(AudioEndpointRole role, short amplitude, TimeSpan? firstChunkDelay = null)
        {
            Endpoint = new AudioEndpointInfo("fake/" + role, role.ToString(), role, IsDefault: true);
            _amplitude = amplitude;
            _firstChunkDelay = firstChunkDelay ?? TimeSpan.Zero;
        }

        public AudioEndpointInfo Endpoint { get; }
        public int Generation => Volatile.Read(ref _generation);
        public int ChunksEmitted { get; private set; }
        public bool IsLost => false;
#pragma warning disable CS0067 // Reserved for real WASAPI device-lost wiring in fakes.
        public event Action? DeviceLost;
#pragma warning restore CS0067

        public Task StartAsync(
            BoundedSampleQueue<AudioChunkSample> sink,
            PrivacyGate privacy,
            CopyAccounting copies,
            CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _generation);
            _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var token = _cts.Token;
            var generation = Generation;
            _loop = Task.Run(async () =>
            {
                if (_firstChunkDelay > TimeSpan.Zero)
                {
                    try
                    {
                        await Task.Delay(_firstChunkDelay, token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        return;
                    }
                }

                long timestamp = 0;
                while (!token.IsCancellationRequested)
                {
                    if (privacy.TryAdmit())
                    {
                        var pcm = ToneS16Stereo(_amplitude, CaptureSession.MixQuantumBytes / 4);
                        sink.TryEnqueue(new AudioChunkSample(48_000, 2, 16, timestamp, generation, pcm, pcm.Length));
                        ChunksEmitted++;
                        timestamp += 100_000;
                    }

                    try
                    {
                        await Task.Delay(10, token).ConfigureAwait(false);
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
                    // Bound shutdown so testhost dispose cannot hang.
                }
            }

            _loop = null;
            _cts?.Dispose();
            _cts = null;
        }

        public async ValueTask DisposeAsync() => await StopAsync().ConfigureAwait(false);
    }
}
