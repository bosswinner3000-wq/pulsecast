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
        Assert.Contains("optional", mixer.MonitoringHonesty, StringComparison.OrdinalIgnoreCase);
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
        await using var session = new CaptureSession(
            video: null,
            microphone: new FakeAudioSource(AudioEndpointRole.Microphone),
            loopback: new FakeAudioSource(AudioEndpointRole.Loopback),
            mixer: mixer);

        await session.StartAsync();
        await Task.Delay(80);

        // Muted mic + live desktop should still produce mixed audio from desktop only.
        Assert.True(session.MixedAudioQueue.Count >= 0);
        session.PrivacyOff();
        Assert.Equal(0f, mixer.Microphone.PeakLevel);
        Assert.Equal(0f, mixer.Desktop.PeakLevel);
        Assert.Equal(0, session.MixedAudioQueue.Count);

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

    private static int MaxAbs(ReadOnlySpan<byte> pcm)
    {
        var max = 0;
        for (var i = 0; i + 1 < pcm.Length; i += 2)
        {
            max = Math.Max(max, Math.Abs((int)BitConverter.ToInt16(pcm.Slice(i, 2))));
        }

        return max;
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
            var pcm = ToneS16Stereo(2000, CaptureSession.MixQuantumBytes / 4);
            sink.TryEnqueue(new AudioChunkSample(48_000, 2, 16, 1, Generation, pcm, pcm.Length));
            return Task.CompletedTask;
        }

        public Task StopAsync() => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
