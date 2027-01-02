using PulseCast.App.Capture;
using PulseCast.App.Models;
using PulseCast.App.Services;
using PulseCast.App.Tests.Fakes;
using Xunit;

namespace PulseCast.App.Tests;

[Collection("PulseCastConfigFile")]
public class MissingAudioDeviceTests : IAsyncLifetime
{
    private const string Lost = "Capture source closed or audio device lost.";
    private static readonly AudioEndpointInfo[] NoDevices = [];
    private readonly string _dir;
    private readonly string _stub;
    private readonly List<Stream> _clients = [];
    private StreamService? _service;

    public MissingAudioDeviceTests()
    {
        Clean();
        _stub = MockHardwareHarness.CreateStubFfmpeg(out _dir);
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await MockHardwareHarness.DisposeQuietly(_service, clients: _clients, dir: _dir);
        Clean();
    }

    [Fact]
    public async Task NoDevices_CreateNoSources()
    {
        var (mic, loop) = CaptureSessionFactory.CreateAudio("@default/mic", "gone", NoDevices, NoDevices);
        Assert.Null(mic);
        Assert.Null(loop);

        AudioEndpointInfo[] outputs =
        [
            new("a", "A", AudioEndpointRole.Loopback, false),
            new("b", "B", AudioEndpointRole.Loopback, true)
        ];
        (mic, loop) = CaptureSessionFactory.CreateAudio(null, "@default/loopback", NoDevices, outputs);
        Assert.Null(mic);
        Assert.Equal("b", loop!.Endpoint.Id);
        await loop.DisposeAsync();

        (_, loop) = CaptureSessionFactory.CreateAudio(null, "a", NoDevices, outputs);
        Assert.Equal("a", loop!.Endpoint.Id);
        await loop.DisposeAsync();
    }

    [Fact]
    public async Task FailedDeviceListing_StillTriesTheDefaultDevices()
    {
        var (mic, loop) = CaptureSessionFactory.CreateAudio(null, "@default/loopback", null, null);
        Assert.Equal("@default/mic", mic?.Endpoint.Id);
        Assert.Equal("@default/loopback", loop?.Endpoint.Id);
        await mic!.DisposeAsync();
        await loop!.DisposeAsync();
    }

    [Fact]
    public async Task FailedDeviceListing_KeepsTheChosenDevices()
    {
        var (mic, loop) = CaptureSessionFactory.CreateAudio("chosen-mic", "chosen-output", null, null);
        Assert.Equal("chosen-mic", mic?.Endpoint.Id);
        Assert.Equal("chosen-output", loop?.Endpoint.Id);
        await mic!.DisposeAsync();
        await loop!.DisposeAsync();
    }

    [Theory(Timeout = 20000)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NoSoundDevices_StillFeedAudioToEncoder_AndTellTheUser(bool fromPreview)
    {
        _service = MockHardwareHarness.CreateIdleService(_stub, pipeClients: _clients);
        var view = new View();
        var session = new StreamSessionController(_service, new PreferencesSession(), view, () => true);
        var source = new CaptureSourceChoice(8, 8, (_, mixer) => CaptureSessionFactory.Create(
            new FakeVideoCaptureSource(8, 8, 1, 2, 3), null, null, mixer))
        {
            CreateAudio = _ => (null, null)
        };
        var config = MockHardwareHarness.CaptureConfig(8, 8);
        if (fromPreview)
        {
            session.CheckReadiness(config, source);
            await session.PreviewSettled;
            Assert.True(_service.IsPreviewing);
        }

        await session.StartAsync(config, source, default);
        Assert.Equal(StreamStatus.Running, _service.Status);
        var received = new byte[CaptureSession.MixQuantumBytes * 5];
        Assert.Equal(received.Length, await PipeTestIo.ReadExactAsync(_clients[1], received, PipeTestIo.DefaultReadTimeout));
        Assert.All(received, b => Assert.Equal(0, b));
        Assert.Contains("No microphone or sound output found", view.ActivityText);
        await session.StopAsync();
    }

    [Fact]
    public async Task Notice_NamesOnlyTheMissingDevice()
    {
        await using var noMic = CaptureSessionFactory.Create(null, null, new FakeAudioCaptureSource(AudioEndpointRole.Loopback), null);
        await using var noOutput = CaptureSessionFactory.Create(null, new FakeAudioCaptureSource(AudioEndpointRole.Microphone), null, null);
        await using var both = CaptureSessionFactory.Create(
            null, new FakeAudioCaptureSource(AudioEndpointRole.Microphone), new FakeAudioCaptureSource(AudioEndpointRole.Loopback), null);
        Assert.StartsWith("No microphone found", noMic.MissingAudioNotice);
        Assert.StartsWith("No sound output found", noOutput.MissingAudioNotice);
        Assert.Null(both.MissingAudioNotice);
    }

    [Theory(Timeout = 25000)]
    [InlineData("h264_mf")]
    [InlineData("h264_nvenc")]
    public async Task FaultDuringStartup_EndsTheWaitPromptly(string encoder)
    {
        var mic = new FakeAudioCaptureSource(AudioEndpointRole.Microphone);
        var launches = 0;
        _service = new StreamService(info =>
        {
            Interlocked.Increment(ref launches);
            _ = Task.Delay(100).ContinueWith(_ => mic.LoseDevice());
            return MockHardwareHarness.CreateIdleProcess(); // Never connects to the pipes.
        })
        {
            FfmpegPath = _stub,
            AllowEncoderFallback = true,
            GracefulQuitDeadline = TimeSpan.FromMilliseconds(200),
            ForcedExitDeadline = TimeSpan.FromSeconds(2)
        };
        var config = MockHardwareHarness.CaptureConfig(8, 8);
        config.ResolvedFfmpegEncoder = encoder;
        await using var capture = new CaptureSession(new FakeVideoCaptureSource(8, 8, 1, 2, 3), mic, null);

        // Well under the 15 second pipe-connect wait.
        await _service.StartAsync(config, captureSession: capture).WaitAsync(TimeSpan.FromSeconds(8));

        Assert.Equal(StreamStatus.Failed, _service.Status);
        Assert.Contains(Lost, _service.LastFailure);
        Assert.Equal(1, launches);
    }

    [Fact(Timeout = 20000)]
    public async Task DeviceLostWhileLive_StaysFatal()
    {
        _service = MockHardwareHarness.CreateIdleService(_stub, pipeClients: _clients);
        var loop = new FakeAudioCaptureSource(AudioEndpointRole.Loopback);
        await using var capture = CaptureSessionFactory.Create(new FakeVideoCaptureSource(8, 8, 1, 2, 3), null, loop, null);
        await _service.StartAsync(MockHardwareHarness.CaptureConfig(8, 8), captureSession: capture);
        Assert.Equal(StreamStatus.Running, _service.Status);

        loop.LoseDevice();

        Assert.True(capture.HasFatalFault);
        Assert.True(SpinWait.SpinUntil(() => _service.Status == StreamStatus.Failed, TimeSpan.FromSeconds(8)));
        Assert.Equal(Lost, _service.LastFailure);
    }

    private static void Clean()
    {
        StreamKeyStore.ResetForTests();
        File.Delete(ConfigurationService.ConfigFilePath);
    }

    private sealed class View : IStreamSessionView
    {
        public string ActivityText { get; set; } = string.Empty;
        public string CurrentStreamKey => MockHardwareHarness.SecretStreamKey;
        public string CurrentAlsoStreamKey => string.Empty;
        public void ShowStatusText(string text) { }
        public void SetStartEnabled(bool enabled) { }
        public void SetStopEnabled(bool enabled) { }
        public void SetEditingEnabled(bool enabled) { }
        public void ShowStatus(SessionStatusView view) { }
        public void RefreshReadiness() { }
    }
}
