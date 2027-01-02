using PulseCast.App.Capture;
using PulseCast.App.Tests.Fakes;
using Xunit;

namespace PulseCast.App.Tests;

public class AudioMixPipelineTests
{
    private const long Tick = AudioMixClock.QuantumTicks;
    private const int Quantum = CaptureSession.MixQuantumBytes;

    [Fact]
    public async Task OutOfStepSources_ProduceOneQuantumPerTick_WithoutGaps()
    {
        await using var session = NewSession();
        var output = new List<short>();
        for (var i = 1; i <= 300; i++)
        {
            Feed(session.MicrophoneQueue, 1000);
            session.AudioPipeline.Step(1, i * Tick - Tick / 2);
            Feed(session.LoopbackQueue, 2000);
            session.AudioPipeline.Step(1, i * Tick);
            output.AddRange(Take(session));
        }

        Assert.Equal(300, output.Count);
        Assert.All(output.Skip(AudioSourceBuffer.CushionQuanta), v => Assert.InRange(v, 2990, 3010));
        Assert.Equal(0, session.Copies.DroppedAudioChunks);
    }

    [Fact]
    public async Task BurstyDelivery_KeepsAudioContinuous()
    {
        await using var session = NewSession();
        var output = new List<short>();
        for (var i = 1; i <= 300; i++)
        {
            Feed(session.MicrophoneQueue, 1000);
            if (i % 2 == 0)
            {
                Feed(session.LoopbackQueue, 2000, quanta: 2);
            }

            session.AudioPipeline.Step(1, i * Tick);
            output.AddRange(Take(session));
        }

        Assert.Equal(300, output.Count);
        Assert.All(output.Skip(4), v => Assert.InRange(v, 2990, 3010));
    }

    [Fact]
    public async Task IdleSources_EmitClockedSilence_AndLateWakeCatchesUp()
    {
        await using var session = NewSession();
        session.AudioPipeline.Step(1, Tick - 1);
        Assert.Equal(0, session.MixedAudioQueue.Count);

        session.AudioPipeline.Step(1, 5 * Tick);
        Assert.Equal(new short[5], Take(session));

        session.AudioPipeline.Step(1, 105 * Tick);
        Assert.Equal(session.MixedAudioQueue.Capacity, session.MixedAudioQueue.Count);
        Assert.Equal(100 - session.MixedAudioQueue.Capacity, session.Copies.DroppedAudioChunks);
    }

    [Fact]
    public async Task NoSources_EmitNothing()
    {
        await using var session = new CaptureSession(null, null, null);
        session.AudioPipeline.Start(1, 0);
        session.AudioPipeline.Step(1, 10 * Tick);
        Assert.Equal(0, session.MixedAudioQueue.Count);
    }

    [Fact]
    public async Task AudioBeforeReader_IsDiscardedWithoutDrops()
    {
        await using var session = NewSession();
        var owner = new object();
        session.AudioPipeline.HoldOutput(owner);
        for (var i = 1; i <= 100; i++)
        {
            Feed(session.MicrophoneQueue, 1000);
            session.AudioPipeline.Step(1, i * Tick);
        }

        Assert.Equal(0, session.MixedAudioQueue.Count);
        Assert.Equal(0, session.Copies.DroppedAudioChunks);
        Assert.True(session.Mixer.Microphone.PeakLevel > 0);

        Feed(session.MicrophoneQueue, 1000, quanta: 3);
        session.AudioPipeline.BeginOutput(owner, 105 * Tick);
        session.AudioPipeline.Step(1, 108 * Tick);
        Assert.Equal(new short[3], Take(session));
    }

    [Fact]
    public async Task StaleBridge_CannotReleaseNewerHold()
    {
        await using var session = NewSession();
        var stale = new object();
        session.AudioPipeline.HoldOutput(stale);
        session.AudioPipeline.HoldOutput(new object());
        session.AudioPipeline.BeginOutput(stale, 0);
        session.AudioPipeline.ReleaseHold(stale);
        session.AudioPipeline.Step(1, 3 * Tick);
        Assert.Equal(0, session.MixedAudioQueue.Count);
    }

    [Fact]
    public async Task PrivacyOff_DropsBufferedAudio_EvenIfCaptureResumesBeforeNextStep()
    {
        await using var session = NewSession();
        Feed(session.MicrophoneQueue, 1000, quanta: 10);
        session.AudioPipeline.Step(1, Tick);
        Assert.Equal(1, session.MixedAudioQueue.Count);

        session.PrivacyOff();
        Assert.Equal(0, session.MixedAudioQueue.Count);
        Assert.Equal(0f, session.Mixer.Microphone.PeakLevel);

        session.Privacy.EnableCapture();
        session.AudioPipeline.Step(1, 10 * Tick);
        Assert.Equal(0, session.MixedAudioQueue.Count);
        session.AudioPipeline.Step(1, 15 * Tick);
        Assert.Equal(new short[5], Take(session));
    }

    [Fact]
    public void ShortBurst_IsReleasedAfterCushionWait()
    {
        var buffer = new AudioSourceBuffer();
        buffer.Write(Pcm(500, Quantum / 2));
        Assert.Equal(0, BitConverter.ToInt16(buffer.Read()));
        var released = buffer.Read();
        Assert.Equal(500, BitConverter.ToInt16(released));
        Assert.Equal(0, BitConverter.ToInt16(released, Quantum / 2));
        Assert.Equal(0, buffer.BufferedBytes);
    }

    [Fact]
    public void Buffer_IsBounded_AndTrimsStandingBacklog()
    {
        var buffer = new AudioSourceBuffer();
        Assert.Equal(5 * Quantum, buffer.Write(Pcm(100, (AudioSourceBuffer.CapacityQuanta + 5) * Quantum)));
        Assert.Equal(AudioSourceBuffer.CapacityQuanta * Quantum, buffer.BufferedBytes);

        buffer.Clear();
        buffer.Write(Pcm(100, 10 * Quantum));
        var trimmed = 0;
        for (var i = 0; i < AudioSourceBuffer.TrimWindowQuanta; i++)
        {
            buffer.Write(Pcm(100, Quantum));
            buffer.Read();
            trimmed += buffer.TrimStanding(1);
        }

        Assert.Equal(AudioSourceBuffer.CushionQuanta * Quantum, buffer.BufferedBytes);
        Assert.Equal(8 * Quantum, trimmed);
    }

    [Fact]
    public async Task Bridge_DoesNotSendAudioQueuedBeforeConnect()
    {
        var mic = new ManualSource(AudioEndpointRole.Microphone);
        await using var session = new CaptureSession(null, mic, null);
        await session.StartAsync();
        Feed(session.MicrophoneQueue, 1000, quanta: 10);
        var deadline = DateTime.UtcNow.AddSeconds(8);
        while (session.MicrophoneQueue.Count > 0 || session.MixedAudioQueue.Count < 5)
        {
            Assert.True(DateTime.UtcNow < deadline, "Mixer produced no audio.");
            await Task.Delay(10);
        }

        await using var bridge = new CapturePipeBridge(session, 16, 16);
        bridge.BeginAccept();
        Assert.Equal(0, session.MixedAudioQueue.Count);

        using var client = PipeTestIo.Connect(bridge.AudioPipePath);
        var received = new byte[Quantum * 3];
        Assert.Equal(received.Length, await PipeTestIo.ReadExactAsync(client, received, PipeTestIo.DefaultReadTimeout));
        Assert.All(received, b => Assert.Equal(0, b));
    }

    private static CaptureSession NewSession()
    {
        var session = new CaptureSession(
            null, new ManualSource(AudioEndpointRole.Microphone), new ManualSource(AudioEndpointRole.Loopback));
        session.AudioPipeline.Start(1, 0);
        return session;
    }

    private static void Feed(BoundedSampleQueue<AudioChunkSample> queue, short value, int quanta = 1)
    {
        var pcm = Pcm(value, quanta * Quantum);
        queue.TryEnqueue(new AudioChunkSample(48_000, 2, 16, 0, 1, pcm, pcm.Length));
    }

    private static byte[] Pcm(short value, int bytes)
    {
        var pcm = new byte[bytes];
        for (var i = 0; i < bytes; i += 2)
        {
            BitConverter.TryWriteBytes(pcm.AsSpan(i), value);
        }

        return pcm;
    }

    private static List<short> Take(CaptureSession session)
    {
        var values = new List<short>();
        while (session.MixedAudioQueue.TryDequeue(out var chunk) && chunk is not null)
        {
            using (chunk)
            {
                values.Add(BitConverter.ToInt16(chunk.Pcm));
            }
        }

        return values;
    }

    private sealed class ManualSource(AudioEndpointRole role) : IAudioCaptureSource
    {
        public AudioEndpointInfo Endpoint { get; } = new("manual/" + role, role.ToString(), role, IsDefault: true);
        public int Generation => 1;
        public bool IsLost => false;
        public event Action? DeviceLost { add { } remove { } }
        public Task StartAsync(BoundedSampleQueue<AudioChunkSample> sink, PrivacyGate privacy, CopyAccounting copies, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StopAsync() => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
