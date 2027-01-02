using System.Collections.Concurrent;
using PulseCast.App.Capture;
using PulseCast.App.Capture.Wasapi;
using Xunit;

namespace PulseCast.App.Tests;

public class AudioChannelProcessingTests
{
    [Theory]
    [InlineData(6, 2, true, true)]   // 5.1 center
    [InlineData(6, 4, true, false)]  // 5.1 rear left
    [InlineData(6, 5, false, true)]  // 5.1 rear right
    [InlineData(4, 2, true, false)]  // quad rear left
    [InlineData(4, 3, false, true)]
    [InlineData(8, 6, true, false)]  // 7.1 side left
    [InlineData(8, 7, false, true)]
    public void SurroundChannels_ReachTheStereoMix(int channels, int channel, bool left, bool right)
    {
        var floats = new byte[channels * 4];
        BitConverter.TryWriteBytes(floats.AsSpan(channel * 4), 0.5f);
        var shorts = new byte[channels * 2];
        BitConverter.TryWriteBytes(shorts.AsSpan(channel * 2), (short)16000);

        var downmix = WasapiCaptureSource.DownmixFor(true, channels, 0)!;
        foreach (var stereo in new[] { downmix.FromFloat32(floats), downmix.FromS16(shorts) })
        {
            Assert.Equal(4, stereo.Length);
            Assert.Equal(left, BitConverter.ToInt16(stereo, 0) > 4000);
            Assert.Equal(right, BitConverter.ToInt16(stereo, 2) > 4000);
        }
    }

    [Fact]
    public void Downmix_UsesTheDeviceChannelMask_AndClips()
    {
        // Front left, front right, LFE, back center.
        var frame = new byte[16];
        BitConverter.TryWriteBytes(frame.AsSpan(12), 0.5f);
        var stereo = WasapiCaptureSource.DownmixFor(true, 4, 0x10B)!.FromFloat32(frame);
        Assert.True(BitConverter.ToInt16(stereo, 0) > 4000);
        Assert.Equal(BitConverter.ToInt16(stereo, 0), BitConverter.ToInt16(stereo, 2));

        var loud = new byte[24];
        for (var i = 0; i < 6; i++) BitConverter.TryWriteBytes(loud.AsSpan(i * 4), 1f);
        Assert.Equal(short.MaxValue, BitConverter.ToInt16(WasapiCaptureSource.DownmixFor(true, 6, 0)!.FromFloat32(loud), 0));
        Assert.Null(WasapiCaptureSource.DownmixFor(true, 2, 0x3));
        Assert.Null(WasapiCaptureSource.DownmixFor(false, 4, 0));
    }

    [Fact]
    public void SurroundOutput_AsksWindowsToConvert()
    {
        const int autoConvert = unchecked((int)0x80000000);
        Assert.Equal(autoConvert, WasapiCaptureSource.PreferredStreamFlags(true, 6) & autoConvert);
        Assert.NotEqual(0, WasapiCaptureSource.PreferredStreamFlags(true, 6) & 0x00020000);
        Assert.Equal(0x00020000, WasapiCaptureSource.PreferredStreamFlags(true, 2));
        Assert.Equal(0, WasapiCaptureSource.PreferredStreamFlags(false, 1));
    }

    [Fact]
    public void ClearerVoice_KeepsLeftAndRightApart()
    {
        var channel = new AudioMixerChannel(AudioMixerChannelId.Microphone, "Microphone") { EqEnabled = true };
        var pcm = Stereo(8000, 0);
        channel.ProcessS16Stereo(pcm);
        for (var i = 0; i < pcm.Length; i += 4) Assert.Equal(0, BitConverter.ToInt16(pcm, i + 2));

        channel.ResetMeter();
        pcm = Stereo(8000, 8000);
        channel.ProcessS16Stereo(pcm);
        for (var i = 0; i < pcm.Length; i += 4) Assert.Equal(BitConverter.ToInt16(pcm, i), BitConverter.ToInt16(pcm, i + 2));

        channel.ResetMeter();
        pcm = Stereo(0, 0);
        channel.ProcessS16Stereo(pcm);
        Assert.All(pcm, b => Assert.Equal(0, b));
    }

    [Fact]
    public void Monitor_DeviceChosenBeforeTurningOn_IsTheOnlyOneOpened()
    {
        var backend = new Backend();
        var mixer = new AudioMixer();
        mixer.Monitor.Backend = backend;
        var once = 0;
        var session = new HeadphoneMonitorSession(mixer, null, new PrivacyGate())
        {
            BetweenReads = () =>
            {
                if (Interlocked.Exchange(ref once, 1) != 0) return;
                mixer.Monitor.DeviceId = "phones";
                mixer.Microphone.MonitoringEnabled = true;
            }
        };
        session.Start();
        try
        {
            Assert.True(SpinWait.SpinUntil(
                () => mixer.Monitor.Status == "Playing in phones.", TimeSpan.FromSeconds(8)));
            Assert.Equal("phones", Assert.Single(backend.Opened));
        }
        finally
        {
            session.Stop();
            Assert.True(session.Join(TimeSpan.FromSeconds(8)));
        }
    }

    private static byte[] Stereo(short left, short right)
    {
        var pcm = new byte[400];
        for (var i = 0; i < pcm.Length; i += 4)
        {
            BitConverter.TryWriteBytes(pcm.AsSpan(i), left);
            BitConverter.TryWriteBytes(pcm.AsSpan(i + 2), right);
        }

        return pcm;
    }

    private sealed class Backend : IMonitorOutputBackend, IMonitorOutput
    {
        public ConcurrentQueue<string> Opened { get; } = new();

        public IReadOnlyList<AudioEndpointInfo> ListOutputs() =>
        [
            new("speakers", "speakers", AudioEndpointRole.Loopback, true),
            new("phones", "phones", AudioEndpointRole.Loopback, false)
        ];

        public IMonitorOutput? Open(string deviceId)
        {
            Opened.Enqueue(deviceId);
            return this;
        }

        public bool Write(ReadOnlySpan<byte> pcm) => true;
        public void Dispose() { }
    }
}
