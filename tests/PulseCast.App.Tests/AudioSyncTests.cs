using PulseCast.App.Capture;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Milestone 4.2 — filter latency compensation, plain sync status, manual offset.</summary>
public class AudioSyncTests
{
    [Fact]
    public void Filters_ReportDeclaredDelay_OnlyWhenEnabled()
    {
        var ch = new AudioMixer().Microphone;
        Assert.Equal(0, ch.ReportedFilterDelayMs);

        ch.NoiseReductionEnabled = true;
        Assert.Equal(AudioFilterLatency.NoiseReductionMs, ch.ReportedFilterDelayMs);

        ch.EqEnabled = true;
        Assert.Equal(
            AudioFilterLatency.NoiseReductionMs + AudioFilterLatency.EqMs,
            ch.ReportedFilterDelayMs);

        ch.CompressorEnabled = true;
        Assert.Equal(
            AudioFilterLatency.NoiseReductionMs + AudioFilterLatency.EqMs + AudioFilterLatency.CompressorMs,
            ch.ReportedFilterDelayMs);

        ch.NoiseReductionEnabled = false;
        ch.EqEnabled = false;
        ch.CompressorEnabled = false;
        Assert.Equal(0, ch.ReportedFilterDelayMs);
    }

    [Fact]
    public void Mixer_SumsCompensation_SoFilteredMicIsNotLateRelativeToDesktop()
    {
        var mixer = new AudioMixer();
        mixer.Microphone.NoiseReductionEnabled = true;
        mixer.Microphone.EqEnabled = true;

        var micDelay = mixer.ComputeOutputDelayMs(AudioMixerChannelId.Microphone);
        var deskDelay = mixer.ComputeOutputDelayMs(AudioMixerChannelId.Desktop);

        // Delay only the earlier desktop by the declared filter-budget difference.
        var difference = AudioFilterLatency.NoiseReductionMs + AudioFilterLatency.EqMs;
        Assert.Equal(0, micDelay);
        Assert.Equal(difference, deskDelay);
        Assert.True(deskDelay > micDelay);
    }

    [Fact]
    public void ManualSyncOffset_BehindAdvanced_ShiftsRelativeDelay()
    {
        var mixer = new AudioMixer();
        mixer.Microphone.NoiseReductionEnabled = true;
        mixer.Microphone.ManualSyncOffsetMs = -5;

        var micDelay = mixer.ComputeOutputDelayMs(AudioMixerChannelId.Microphone);
        var deskDelay = mixer.ComputeOutputDelayMs(AudioMixerChannelId.Desktop);
        var difference = AudioFilterLatency.NoiseReductionMs;

        // Filtered mic compensation is 0; a negative offset cannot advance past 0.
        Assert.Equal(0, micDelay);
        Assert.Equal(difference, deskDelay);
        Assert.True(micDelay < deskDelay);
    }

    [Fact]
    public void ManualSyncOffset_ClampsToSafeRange()
    {
        var ch = new AudioMixer().Microphone;
        ch.ManualSyncOffsetMs = 9999;
        Assert.Equal(AudioMixerChannel.MaxManualSyncOffsetMs, ch.ManualSyncOffsetMs);
        ch.ManualSyncOffsetMs = -9999;
        Assert.Equal(AudioMixerChannel.MinManualSyncOffsetMs, ch.ManualSyncOffsetMs);
        ch.ManualSyncOffsetMs = double.NaN;
        Assert.Equal(0, ch.ManualSyncOffsetMs);
        ch.ManualSyncOffsetMs = double.PositiveInfinity;
        Assert.Equal(0, ch.ManualSyncOffsetMs);
        ch.ManualSyncOffsetMs = double.NegativeInfinity;
        Assert.Equal(0, ch.ManualSyncOffsetMs);
    }

    [Fact]
    public void SyncStatus_FromMeasuredValuesOnly_PlainEnglish()
    {
        var ch = new AudioMixer().Microphone;
        Assert.Equal("Not measured yet", ch.SyncStatusPlain);

        ch.SetMeasuredSkewMs(4);
        Assert.Equal("In sync", ch.SyncStatusPlain);

        ch.SetMeasuredSkewMs(40);
        Assert.Equal("Mic about 40 ms late", ch.SyncStatusPlain);

        ch.SetMeasuredSkewMs(-25.4);
        Assert.Equal("Mic about 25 ms early", ch.SyncStatusPlain);

        ch.SetMeasuredSkewMs(null);
        Assert.Equal("Not measured yet", ch.SyncStatusPlain);

        ch.SetMeasuredSkewMs(double.NaN);
        Assert.Equal("Not measured yet", ch.SyncStatusPlain);
        ch.SetMeasuredSkewMs(double.PositiveInfinity);
        Assert.Equal("Not measured yet", ch.SyncStatusPlain);
    }

    [Fact]
    public void SyncStatus_DesktopUsesPlainLabel()
    {
        var ch = new AudioMixer().Desktop;
        ch.SetMeasuredSkewMs(18);
        Assert.Equal("Desktop about 18 ms late", ch.SyncStatusPlain);
    }

    [Fact]
    public void DelayBuffer_ShiftsAudioByRequestedMilliseconds()
    {
        // 10 ms at 48 kHz stereo s16 = 48000/100 * 4 = 1920 bytes
        var buffer = new AudioDelayBuffer(sampleRate: 48_000, channels: 2, bitsPerSample: 16);
        buffer.SetDelayMs(10);

        var first = ToneS16Stereo(amplitude: 1000, frames: CaptureSession.MixQuantumBytes / 4);
        var second = ToneS16Stereo(amplitude: 2000, frames: CaptureSession.MixQuantumBytes / 4);
        buffer.Process(first);
        // First quantum should be silence (delay not yet filled).
        Assert.True(AllZero(first));

        buffer.Process(second);
        // After ≥10 ms of input, delayed output carries the first tone.
        Assert.Equal(1000, BitConverter.ToInt16(second, 0));
    }

    [Fact]
    public void DelayBuffer_NonFiniteOrHugeDelay_ClampsSafely()
    {
        var buffer = new AudioDelayBuffer();
        buffer.SetDelayMs(double.NaN);
        Assert.Equal(0, buffer.DelayMs);
        buffer.SetDelayMs(double.PositiveInfinity);
        Assert.Equal(0, buffer.DelayMs);
        buffer.SetDelayMs(-12);
        Assert.Equal(0, buffer.DelayMs);
        buffer.SetDelayMs(9_999);
        Assert.Equal(AudioDelayBuffer.MaxDelayMs, buffer.DelayMs);
    }

    [Fact]
    public void DelayBuffer_ConcurrentSetProcessReset_DoesNotThrow()
    {
        var buffer = new AudioDelayBuffer();
        buffer.SetDelayMs(8);
        var fault = 0;
        Parallel.For(0, 200, i =>
        {
            try
            {
                if (i % 5 == 0)
                {
                    buffer.SetDelayMs(i % 17);
                }

                var pcm = ToneS16Stereo(1200, CaptureSession.MixQuantumBytes / 4);
                buffer.Process(pcm);
                if (i % 11 == 0)
                {
                    buffer.Reset();
                }
            }
            catch
            {
                Interlocked.Increment(ref fault);
            }
        });

        Assert.Equal(0, fault);
    }

    [Fact]
    public void Mixer_ProcessAlignedPair_AppliesCompensationDelay()
    {
        var mixer = new AudioMixer();
        // NR+EQ+Comp = 11 ms > mix quantum (~10 ms), so the earlier desktop quantum is silence.
        mixer.Microphone.NoiseReductionEnabled = true;
        mixer.Microphone.EqEnabled = true;
        mixer.Microphone.CompressorEnabled = true;
        Assert.Equal(0, mixer.ComputeOutputDelayMs(AudioMixerChannelId.Microphone));
        Assert.True(mixer.ComputeOutputDelayMs(AudioMixerChannelId.Desktop) > 10);

        var mic = ToneS16Stereo(3000, CaptureSession.MixQuantumBytes / 4);
        var desk = ToneS16Stereo(4000, CaptureSession.MixQuantumBytes / 4);
        mixer.ProcessAlignedPair(mic, desk);

        // Filtered mic is the later declared-budget channel, so it is processed in place
        // and not delayed. Desktop is delayed by the 11 ms difference, so the first
        // 10 ms quantum is still silence.
        Assert.False(AllZero(mic));
        Assert.True(AllZero(desk));
        Assert.Contains("VST", mixer.DeepVstHonesty, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Not measured yet", mixer.SyncHonesty, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("delay", mixer.SyncHonesty, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ProcessAlignedPair_PositiveManualOffset_DelaysThatSource()
    {
        var mixer = new AudioMixer();
        mixer.Microphone.ManualSyncOffsetMs = 10;
        Assert.Equal(10, mixer.ComputeOutputDelayMs(AudioMixerChannelId.Microphone));
        Assert.Equal(0, mixer.ComputeOutputDelayMs(AudioMixerChannelId.Desktop));

        var mic = ToneS16Stereo(3000, CaptureSession.MixQuantumBytes / 4);
        var desk = ToneS16Stereo(4000, CaptureSession.MixQuantumBytes / 4);
        mixer.ProcessAlignedPair(mic, desk);

        Assert.True(AllZero(mic));
        Assert.Equal(4000, BitConverter.ToInt16(desk, 0));

        var mic2 = ToneS16Stereo(3500, CaptureSession.MixQuantumBytes / 4);
        var desk2 = ToneS16Stereo(4500, CaptureSession.MixQuantumBytes / 4);
        mixer.ProcessAlignedPair(mic2, desk2);
        Assert.Equal(3000, BitConverter.ToInt16(mic2, 0));
        Assert.Equal(4500, BitConverter.ToInt16(desk2, 0));
    }

    [Fact]
    public void ProcessAlignedPair_NegativeOffset_WithoutCompensation_DoesNotAdvance()
    {
        var mixer = new AudioMixer();
        mixer.Microphone.ManualSyncOffsetMs = -40;
        Assert.Equal(0, mixer.ComputeOutputDelayMs(AudioMixerChannelId.Microphone));
        Assert.Equal(0, mixer.ComputeOutputDelayMs(AudioMixerChannelId.Desktop));

        var mic = ToneS16Stereo(2200, CaptureSession.MixQuantumBytes / 4);
        var desk = ToneS16Stereo(3300, CaptureSession.MixQuantumBytes / 4);
        mixer.ProcessAlignedPair(mic, desk);

        Assert.Equal(2200, BitConverter.ToInt16(mic, 0));
        Assert.Equal(3300, BitConverter.ToInt16(desk, 0));
    }

    [Fact]
    public void ProcessAlignedPair_Bypass_WhenFiltersAndOffsetAreOff()
    {
        var mixer = new AudioMixer();
        var mic = ToneS16Stereo(1800, CaptureSession.MixQuantumBytes / 4);
        var desk = ToneS16Stereo(1900, CaptureSession.MixQuantumBytes / 4);
        var micCopy = mic.ToArray();
        var deskCopy = desk.ToArray();
        mixer.ProcessAlignedPair(mic, desk);
        Assert.Equal(micCopy, mic);
        Assert.Equal(deskCopy, desk);
        Assert.Equal(0, mixer.ComputeOutputDelayMs(AudioMixerChannelId.Microphone));
    }

    [Fact]
    public void Filters_OnAlignedPath_ChangeSignal_AndBypassWhenOff()
    {
        var mixer = new AudioMixer();
        var quiet = ToneS16Stereo(40, CaptureSession.MixQuantumBytes / 4);
        mixer.ProcessAlignedPair(quiet, ToneS16Stereo(40, CaptureSession.MixQuantumBytes / 4));
        Assert.Equal(40, BitConverter.ToInt16(quiet, 0));

        mixer.Microphone.NoiseReductionEnabled = true;
        var gated = ToneS16Stereo(40, CaptureSession.MixQuantumBytes / 4);
        var desk = ToneS16Stereo(40, CaptureSession.MixQuantumBytes / 4);
        mixer.ProcessAlignedPair(gated, desk);
        // Filtered mic is the later declared-budget channel, so it is not delayed.
        Assert.True(AllZero(gated));
        Assert.Equal(0, BitConverter.ToInt16(desk, 0)); // desktop delayed by the 8 ms difference
    }

    [Fact]
    public void ProcessAlignedSolo_DoesNotDelayByMissingPeerFilterBudget()
    {
        var mixer = new AudioMixer();
        mixer.Desktop.NoiseReductionEnabled = true;
        mixer.Desktop.EqEnabled = true;
        mixer.Desktop.CompressorEnabled = true;
        Assert.True(mixer.Desktop.ReportedFilterDelayMs > 10);
        Assert.Equal(0, mixer.ComputeSoloDelayMs(AudioMixerChannelId.Microphone));

        var mic = ToneS16Stereo(2800, CaptureSession.MixQuantumBytes / 4);
        mixer.ProcessAlignedSolo(AudioMixerChannelId.Microphone, mic);
        Assert.Equal(2800, BitConverter.ToInt16(mic, 0));
    }

    [Fact]
    public void ProcessAlignedSolo_AppliesOwnManualOffsetOnly()
    {
        var mixer = new AudioMixer();
        mixer.Desktop.NoiseReductionEnabled = true;
        mixer.Microphone.ManualSyncOffsetMs = 10;
        Assert.Equal(10, mixer.ComputeSoloDelayMs(AudioMixerChannelId.Microphone));

        var first = ToneS16Stereo(2100, CaptureSession.MixQuantumBytes / 4);
        mixer.ProcessAlignedSolo(AudioMixerChannelId.Microphone, first);
        Assert.True(AllZero(first));

        var second = ToneS16Stereo(2200, CaptureSession.MixQuantumBytes / 4);
        mixer.ProcessAlignedSolo(AudioMixerChannelId.Microphone, second);
        Assert.Equal(2100, BitConverter.ToInt16(second, 0));
    }

    [Fact]
    public void ResetMeters_ClearsDelayLine_WithoutLosingOffsetOrFilters()
    {
        var mixer = new AudioMixer();
        mixer.Microphone.ManualSyncOffsetMs = 10;
        mixer.Microphone.EqEnabled = true;
        mixer.Desktop.CompressorEnabled = true;

        var mic = ToneS16Stereo(2500, CaptureSession.MixQuantumBytes / 4);
        var desk = ToneS16Stereo(2600, CaptureSession.MixQuantumBytes / 4);
        mixer.ProcessAlignedPair(mic, desk);
        Assert.True(AllZero(mic));

        mixer.ResetMeters();
        Assert.Equal(10, mixer.Microphone.ManualSyncOffsetMs);
        Assert.True(mixer.Microphone.EqEnabled);
        Assert.True(mixer.Desktop.CompressorEnabled);
        Assert.Equal(0f, mixer.Microphone.PeakLevel);

        var micAfter = ToneS16Stereo(2500, CaptureSession.MixQuantumBytes / 4);
        var deskAfter = ToneS16Stereo(2600, CaptureSession.MixQuantumBytes / 4);
        mixer.ProcessAlignedPair(micAfter, deskAfter);
        Assert.True(AllZero(micAfter));
    }

    [Fact]
    public async Task CaptureSession_AppliesSyncCompensation_DuringMix()
    {
        var mixer = new AudioMixer();
        mixer.Microphone.ManualSyncOffsetMs = 10;
        await using var mic = new ContinuousToneSource(AudioEndpointRole.Microphone, amplitude: 2000);
        await using var loop = new ContinuousToneSource(AudioEndpointRole.Loopback, amplitude: 2000);
        await using var session = new CaptureSession(
            video: null,
            microphone: mic,
            loopback: loop,
            mixer: mixer);

        await session.StartAsync();
        await WaitForChunksAsync(mic, loop);
        Assert.True(mixer.ComputeOutputDelayMs(AudioMixerChannelId.Microphone) >= 10);

        // Startup can pad a missing peer with silence, and a 10 ms mic delay holds the
        // first mic quantum. Observe a desktop-heavy quantum, then the filled mix.
        var sawDesktopHeavy = false;
        var sawFilledMix = false;
        var deadline = DateTime.UtcNow.AddSeconds(8);
        while (DateTime.UtcNow < deadline && !(sawDesktopHeavy && sawFilledMix))
        {
            if (session.MixedAudioQueue.TryDequeue(out var sample) && sample is not null)
            {
                try
                {
                    var first = BitConverter.ToInt16(sample.Pcm.ToArray(), 0);
                    if (Math.Abs(first - 2000) <= 10 || first == 0)
                    {
                        sawDesktopHeavy = true;
                    }

                    if (Math.Abs(first - 4000) <= 10)
                    {
                        sawFilledMix = true;
                    }
                }
                finally
                {
                    sample.Dispose();
                }
            }
            else
            {
                await Task.Delay(10);
            }
        }

        Assert.True(sawDesktopHeavy, "Expected a mixed quantum before the mic delay line filled.");
        Assert.True(sawFilledMix, "Expected mic+desktop mix after the 10 ms sync delay filled.");
        await session.StopAsync();
        Assert.Equal(10, mixer.Microphone.ManualSyncOffsetMs);
    }

    [Fact]
    public async Task CaptureSession_StopAndPrivacy_ResetDelayWithoutLosingUserSettings()
    {
        var mixer = new AudioMixer();
        mixer.Microphone.NoiseReductionEnabled = true;
        mixer.Microphone.ManualSyncOffsetMs = 12;
        mixer.Desktop.Level = 0.5f;
        await using var mic = new ContinuousToneSource(AudioEndpointRole.Microphone, amplitude: 3000);
        await using var loop = new ContinuousToneSource(AudioEndpointRole.Loopback, amplitude: 3000);
        await using var session = new CaptureSession(
            video: null,
            microphone: mic,
            loopback: loop,
            mixer: mixer);

        await session.StartAsync();
        await WaitForChunksAsync(mic, loop);
        await DequeueFirstMixedAsync(session);

        session.PrivacyOff();
        Assert.True(mixer.Microphone.NoiseReductionEnabled);
        Assert.Equal(12, mixer.Microphone.ManualSyncOffsetMs);
        Assert.Equal(0.5f, mixer.Desktop.Level);
        await WaitForPeakZeroAsync(mixer);

        await session.StopAsync();
        Assert.True(mixer.Microphone.NoiseReductionEnabled);
        Assert.Equal(12, mixer.Microphone.ManualSyncOffsetMs);
        Assert.Equal(0.5f, mixer.Desktop.Level);
        Assert.Equal(0f, mixer.Microphone.PeakLevel);
        Assert.Equal(0f, mixer.Desktop.PeakLevel);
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

    private static async Task WaitForPeakZeroAsync(AudioMixer mixer)
    {
        var deadline = DateTime.UtcNow.AddSeconds(2);
        while (DateTime.UtcNow < deadline)
        {
            if (mixer.Microphone.PeakLevel == 0f && mixer.Desktop.PeakLevel == 0f)
            {
                return;
            }

            await Task.Delay(10);
        }

        throw new TimeoutException("Mixer peaks did not return to zero after privacy-off.");
    }

    private static async Task WaitForChunksAsync(params ContinuousToneSource[] sources)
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

    private static async Task<byte[]> DequeueFirstMixedAsync(CaptureSession session)
        => await DequeueMixedMatchingAsync(session, firstSample: null);

    private static async Task<byte[]> DequeueMixedMatchingAsync(CaptureSession session, short? firstSample)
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

    private sealed class ContinuousToneSource : IAudioCaptureSource
    {
        private readonly short _amplitude;
        private CancellationTokenSource? _cts;
        private Task? _loop;
        private int _generation;

        public ContinuousToneSource(AudioEndpointRole role, short amplitude)
        {
            Endpoint = new AudioEndpointInfo("fake/" + role, role.ToString(), role, IsDefault: true);
            _amplitude = amplitude;
        }

        public AudioEndpointInfo Endpoint { get; }
        public int Generation => Volatile.Read(ref _generation);
        public int ChunksEmitted { get; private set; }
        public bool IsLost => false;
#pragma warning disable CS0067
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
                long timestamp = 0;
                // Deliver at the real-time rate the mix clock consumes.
                var clock = System.Diagnostics.Stopwatch.StartNew();
                long sent = 0;
                while (!token.IsCancellationRequested)
                {
                    for (; sent <= clock.ElapsedMilliseconds / 10; sent++)
                    {
                        if (!privacy.TryAdmit())
                        {
                            continue;
                        }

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
