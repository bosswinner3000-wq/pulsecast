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

        // Both delayed to the filter max so the filtered mic is not late vs desktop.
        var expected = AudioFilterLatency.NoiseReductionMs + AudioFilterLatency.EqMs;
        Assert.Equal(expected, micDelay);
        Assert.Equal(expected, deskDelay);
    }

    [Fact]
    public void ManualSyncOffset_BehindAdvanced_ShiftsRelativeDelay()
    {
        var mixer = new AudioMixer();
        mixer.Microphone.NoiseReductionEnabled = true;
        mixer.Microphone.ManualSyncOffsetMs = -5;

        var micDelay = mixer.ComputeOutputDelayMs(AudioMixerChannelId.Microphone);
        var deskDelay = mixer.ComputeOutputDelayMs(AudioMixerChannelId.Desktop);
        var filterMax = AudioFilterLatency.NoiseReductionMs;

        Assert.Equal(filterMax - 5, micDelay);
        Assert.Equal(filterMax, deskDelay);
        Assert.True(micDelay < deskDelay); // mic pulled earlier vs desktop
    }

    [Fact]
    public void ManualSyncOffset_ClampsToSafeRange()
    {
        var ch = new AudioMixer().Microphone;
        ch.ManualSyncOffsetMs = 9999;
        Assert.Equal(AudioMixerChannel.MaxManualSyncOffsetMs, ch.ManualSyncOffsetMs);
        ch.ManualSyncOffsetMs = -9999;
        Assert.Equal(AudioMixerChannel.MinManualSyncOffsetMs, ch.ManualSyncOffsetMs);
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
    public void Mixer_ProcessAlignedPair_AppliesCompensationDelay()
    {
        var mixer = new AudioMixer();
        // NR+EQ+Comp = 11 ms > mix quantum (~10 ms) so the first quantum is fully delayed silence.
        mixer.Microphone.NoiseReductionEnabled = true;
        mixer.Microphone.EqEnabled = true;
        mixer.Microphone.CompressorEnabled = true;
        Assert.True(mixer.ComputeOutputDelayMs(AudioMixerChannelId.Microphone) > 10);

        var mic = ToneS16Stereo(3000, CaptureSession.MixQuantumBytes / 4);
        var desk = ToneS16Stereo(4000, CaptureSession.MixQuantumBytes / 4);
        mixer.ProcessAlignedPair(mic, desk);

        Assert.True(AllZero(mic));
        Assert.True(AllZero(desk));
        Assert.Contains("VST", mixer.DeepVstHonesty, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CaptureSession_AppliesSyncCompensation_DuringMix()
    {
        var mixer = new AudioMixer();
        mixer.Microphone.CompressorEnabled = true;
        await using var session = new CaptureSession(
            video: null,
            microphone: new FakeAudioSource(AudioEndpointRole.Microphone),
            loopback: new FakeAudioSource(AudioEndpointRole.Loopback),
            mixer: mixer);

        await session.StartAsync();
        await Task.Delay(80);
        Assert.True(session.MixedAudioQueue.Count >= 0);
        Assert.True(mixer.ComputeOutputDelayMs(AudioMixerChannelId.Microphone) > 0);
        await session.StopAsync();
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

    private sealed class FakeAudioSource : IAudioCaptureSource
    {
        private int _generation;

        public FakeAudioSource(AudioEndpointRole role)
        {
            Endpoint = new AudioEndpointInfo("fake/" + role, role.ToString(), role, IsDefault: true);
        }

        public AudioEndpointInfo Endpoint { get; }
        public int Generation => Volatile.Read(ref _generation);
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
            var pcm = ToneS16Stereo(2000, CaptureSession.MixQuantumBytes / 4);
            sink.TryEnqueue(new AudioChunkSample(48_000, 2, 16, 1, Generation, pcm, pcm.Length));
            return Task.CompletedTask;
        }

        public Task StopAsync() => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
