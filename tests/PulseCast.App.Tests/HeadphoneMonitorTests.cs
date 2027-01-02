using System.Collections.Concurrent;
using PulseCast.App.Capture;
using Xunit;

namespace PulseCast.App.Tests;

public class HeadphoneMonitorTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(8);

    [Fact]
    public void OffByDefault_OpensNothing()
    {
        using var rig = new Rig();
        rig.Session.Offer(Pcm(100), Pcm(200));
        Thread.Sleep(50);
        Assert.Empty(rig.Backend.Opened);
        Assert.Equal(HeadphoneMonitor.IdleStatus, rig.Mixer.Monitor.Status);
    }

    [Fact]
    public void SeparateDevice_PlaysOnlyMonitoredSources_AndLeavesInputsAlone()
    {
        using var rig = new Rig(captured: "speakers");
        rig.Mixer.Microphone.MonitoringEnabled = true;
        var mic = Pcm(1000);
        var desk = Pcm(2000);
        rig.PlayUntilHeard(mic, desk, 1000);
        Assert.Equal("phones", Assert.Single(rig.Backend.Opened));
        Assert.False(rig.Loopback.IsExcludingSelf);

        rig.Mixer.Desktop.MonitoringEnabled = true;
        rig.PlayUntilHeard(mic, desk, 3000);
        Assert.Equal(Pcm(1000), mic);
        Assert.Equal(Pcm(2000), desk);

        rig.Mixer.Microphone.MonitoringEnabled = false;
        rig.Mixer.Desktop.MonitoringEnabled = false;
        Until(() => rig.Backend.Closed == 1);
    }

    [Fact]
    public void CapturedDevice_StaysSilent_WhenAnotherOutputExists()
    {
        using var rig = new Rig(captured: "phones");
        rig.Mixer.Microphone.MonitoringEnabled = true;
        Until(() => rig.Mixer.Monitor.Status == HeadphoneMonitor.NeedsSecondDeviceStatus);
        Assert.Empty(rig.Backend.Opened);
        Assert.False(rig.Loopback.IsExcludingSelf);

        rig.Mixer.Monitor.DeviceId = "speakers";
        rig.PlayUntilHeard(Pcm(500), null, 500);
        Assert.Equal("speakers", Assert.Single(rig.Backend.Opened));
    }

    [Fact]
    public void OnlyDevice_StaysSilent_WhenExclusionIsUnavailable()
    {
        using var rig = new Rig(captured: "phones", canExclude: false, single: true);
        rig.Mixer.Microphone.MonitoringEnabled = true;
        Until(() => rig.Mixer.Monitor.Status == HeadphoneMonitor.SharedUnavailableStatus);
        Assert.Empty(rig.Backend.Opened);
    }

    [Fact]
    public void OnlyDevice_StopsWhenAnotherOutputAppears()
    {
        using var rig = new Rig(captured: "phones", single: true);
        rig.Mixer.Monitor.DeviceId = "phones";
        rig.Mixer.Microphone.MonitoringEnabled = true;
        rig.PlayUntilHeard(Pcm(500), null, 500);
        rig.Backend.Single = false;
        Until(() => rig.Mixer.Monitor.Status == HeadphoneMonitor.NeedsSecondDeviceStatus);
        Assert.Equal(1, rig.Backend.Closed);
        Assert.False(rig.Loopback.IsExcludingSelf);
    }

    [Fact]
    public void MissingChosenDevice_PlaysWhenItReturns()
    {
        using var rig = new Rig(captured: "phones", single: true);
        rig.Mixer.Monitor.DeviceId = "speakers";
        rig.Mixer.Microphone.MonitoringEnabled = true;
        Until(() => rig.Mixer.Monitor.Status == HeadphoneMonitor.NoDeviceStatus);
        rig.Backend.Single = false;
        rig.PlayUntilHeard(Pcm(500), null, 500);
        Assert.Equal("speakers", Assert.Single(rig.Backend.Opened));
    }

    [Fact]
    public void OnlyDevice_PlaysOnlyWhileExcluded()
    {
        using var rig = new Rig(captured: "phones", single: true);
        rig.Backend.OnOpen = () => Assert.True(rig.Loopback.IsExcludingSelf);
        rig.Mixer.Microphone.MonitoringEnabled = true;
        rig.PlayUntilHeard(Pcm(500), null, 500);

        rig.Loopback.IsExcludingSelf = false;
        rig.Session.Offer(Pcm(500), null);
        Until(() => rig.Mixer.Monitor.Status == HeadphoneMonitor.FailedStatus);
        Assert.Equal(1, rig.Backend.Closed);
    }

    [Fact]
    public void TurningOff_RestoresNormalCapture()
    {
        using var rig = new Rig(captured: "phones", single: true);
        rig.Mixer.Microphone.MonitoringEnabled = true;
        rig.PlayUntilHeard(Pcm(500), null, 500);
        rig.Mixer.Microphone.MonitoringEnabled = false;
        Until(() => !rig.Loopback.IsExcludingSelf);
    }

    [Fact]
    public void UnresolvedCaptureDevice_CountsAsOverlap_AndMissingChoiceIsNotReplaced()
    {
        Assert.True(HeadphoneMonitor.WouldFeedBack("phones", Device("@default/loopback")));
        Assert.False(HeadphoneMonitor.WouldFeedBack("phones", null));
        Assert.Null(HeadphoneMonitor.ChooseDevice([Device("phones", true)], "gone"));
    }

    [Fact]
    public void Choices_KeepMissingDevice()
    {
        var mixer = new AudioMixer();
        mixer.Monitor.Backend = new FakeBackend();
        mixer.Monitor.DeviceId = "gone";
        var choices = mixer.Monitor.ListChoices();
        Assert.Null(choices[0].Id);
        Assert.Contains(choices, c => c.Id == "gone");
    }

    [Fact]
    public void AutomaticChoice_FollowsDefaultChange_ThroughFeedbackCheck()
    {
        using var rig = new Rig(captured: "speakers");
        rig.Mixer.Microphone.MonitoringEnabled = true;
        rig.PlayUntilHeard(Pcm(500), null, 500);
        rig.Backend.DefaultId = "speakers";
        Until(() => rig.Mixer.Monitor.Status == HeadphoneMonitor.NeedsSecondDeviceStatus);
        Assert.Equal(1, rig.Backend.Closed);
        Assert.Equal("phones", Assert.Single(rig.Backend.Opened));
    }

    [Fact]
    public void ExclusionHandshake_IgnoresAnswersToEarlierRequests()
    {
        var handshake = new CaptureExclusionHandshake();
        var first = handshake.Begin();
        handshake.Answer(first, true);
        Assert.True(handshake.IsActive);
        handshake.End();
        var second = handshake.Begin();
        Assert.Null(handshake.Result(second));
        Assert.False(handshake.IsActive);
        handshake.Answer(second, false);
        Assert.False(handshake.Result(second));
    }

    [Fact]
    public void PrivacyOff_ClosesOutput()
    {
        using var rig = new Rig();
        rig.Mixer.Microphone.MonitoringEnabled = true;
        rig.PlayUntilHeard(Pcm(500), null, 500);
        rig.Privacy.PrivacyOff();
        Until(() => rig.Backend.Closed == 1);
    }

    [Fact]
    public void FailingDevice_ReportsAndRetriesAfterToggle()
    {
        using var rig = new Rig();
        rig.Backend.FailWrites = true;
        rig.Mixer.Microphone.MonitoringEnabled = true;
        Until(() =>
        {
            rig.Session.Offer(Pcm(500), null);
            return rig.Mixer.Monitor.Status == HeadphoneMonitor.FailedStatus;
        });

        rig.Backend.FailWrites = false;
        rig.Mixer.Microphone.MonitoringEnabled = false;
        Until(() => rig.Mixer.Monitor.SessionStatus is null);
        rig.Mixer.Microphone.MonitoringEnabled = true;
        rig.PlayUntilHeard(Pcm(500), null, 500);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task StalledDevice_DoesNotStallOrChangeLiveMix(bool withDesktop)
    {
        var backend = new FakeBackend();
        using var stall = new ManualResetEventSlim();
        backend.Stall = stall;
        var mixer = new AudioMixer();
        mixer.Monitor.Backend = backend;
        mixer.Microphone.MonitoringEnabled = true;
        var session = new CaptureSession(
            null,
            new FakeSource(Device("mic")),
            withDesktop ? new FakeSource(Device("speakers")) : null,
            mixer: mixer) { MonitorPlaybackEnabled = true };
        try
        {
            session.AudioPipeline.Start(1, 0);
            Until(() => !backend.Opened.IsEmpty);
            session.MicrophoneQueue.TryEnqueue(new AudioChunkSample(48_000, 2, 16, 0, 1, Pcm(1000, 40), 40 * CaptureSession.MixQuantumBytes));

                for (var i = 1; i <= 40; i++)
            {
                session.AudioPipeline.Step(1, i * AudioMixClock.QuantumTicks);
                Assert.True(session.MixedAudioQueue.TryDequeue(out var chunk));
                using (chunk)
                {
                    Assert.Equal(1000, BitConverter.ToInt16(chunk!.Pcm));
                }
            }

            var tick = 40;
            Until(() =>
            {
                session.AudioPipeline.Step(1, ++tick * AudioMixClock.QuantumTicks);
                session.MixedAudioQueue.Flush();
                return backend.Writes > 0;
            });
            // Returns even though the device stays stuck.
            await Task.Run(session.AudioPipeline.Stop).WaitAsync(Wait);
            Assert.Equal(HeadphoneMonitor.WaitingStatus, mixer.Monitor.Status);
        }
        finally
        {
            stall.Set();
            await session.DisposeAsync();
        }
    }

    private static void Until(Func<bool> condition)
        => Assert.True(SpinWait.SpinUntil(condition, Wait), "Timed out waiting for the monitor.");

    private static AudioEndpointInfo Device(string id, bool isDefault = false)
        => new(id, id, AudioEndpointRole.Loopback, isDefault);

    private static byte[] Pcm(short value, int quanta = 1)
    {
        var pcm = new byte[quanta * CaptureSession.MixQuantumBytes];
        for (var i = 0; i < pcm.Length; i += 2)
        {
            BitConverter.TryWriteBytes(pcm.AsSpan(i), value);
        }

        return pcm;
    }

    private sealed class Rig : IDisposable
    {
        public Rig(string captured = "speakers", bool canExclude = true, bool single = false)
        {
            Backend.Single = single;
            Mixer.Monitor.Backend = Backend;
            Loopback = new FakeSource(Device(captured)) { CanExclude = canExclude };
            Session = new HeadphoneMonitorSession(Mixer, Loopback, Privacy) { DefaultCheckMs = 10 };
            Session.Start();
        }

        public AudioMixer Mixer { get; } = new();
        public FakeBackend Backend { get; } = new();
        public PrivacyGate Privacy { get; } = new();
        public FakeSource Loopback { get; }
        public HeadphoneMonitorSession Session { get; }

        public void PlayUntilHeard(byte[]? mic, byte[]? desk, short expected) => Until(() =>
        {
            Session.Offer(mic, desk);
            Thread.Sleep(5);
            return Backend.Last == expected;
        });

        public void Dispose()
        {
            Session.Stop();
            Assert.True(Session.Join(Wait));
        }
    }

    private sealed class FakeBackend : IMonitorOutputBackend
    {
        public ConcurrentQueue<string> Opened { get; } = new();
        public Action? OnOpen;
        public ManualResetEventSlim? Stall;
        public volatile bool FailWrites;
        public volatile int Closed;
        public volatile int Writes;
        public volatile int Last;

        public volatile string DefaultId = "phones";

        public IReadOnlyList<AudioEndpointInfo> ListOutputs()
            => Single ? [Device("phones", true)] : [Device("speakers", DefaultId == "speakers"), Device("phones", DefaultId == "phones")];

        public volatile bool Single;

        public IMonitorOutput? Open(string deviceId)
        {
            OnOpen?.Invoke();
            Opened.Enqueue(deviceId);
            return new Output(this);
        }

        private sealed class Output(FakeBackend owner) : IMonitorOutput
        {
            public bool Write(ReadOnlySpan<byte> pcm)
            {
                owner.Writes++;
                owner.Stall?.Wait(TimeSpan.FromSeconds(25));
                if (owner.FailWrites)
                {
                    throw new InvalidOperationException("device failed");
                }

                owner.Last = BitConverter.ToInt16(pcm);
                return true;
            }

            public void Dispose() => owner.Closed++;
        }
    }

    private sealed class FakeSource(AudioEndpointInfo endpoint) : IAudioCaptureSource, ISelfExcludingLoopback
    {
        private volatile bool _excluding;
        public bool CanExclude { get; init; }
        public bool IsExcludingSelf { get => _excluding; set => _excluding = value; }
        public bool SetExcludeSelf(bool exclude, CancellationToken token) => _excluding = exclude && CanExclude;
        public AudioEndpointInfo Endpoint => endpoint;
        public int Generation => 1;
        public bool IsLost => false;
        public event Action? DeviceLost { add { } remove { } }
        public Task StartAsync(BoundedSampleQueue<AudioChunkSample> sink, PrivacyGate privacy, CopyAccounting copies, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StopAsync() => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
