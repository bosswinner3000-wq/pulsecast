using PulseCast.App.Capture;
using PulseCast.App.Capture.Camera;
using PulseCast.App.Capture.Phone;
using PulseCast.App.Models;
using PulseCast.App.Services;
using PulseCast.App.Tests.Fakes;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Capture without an output before Go live. Fake screen, simulated cameras, stub FFmpeg.</summary>
[Collection("PulseCastConfigFile")]
public class PreviewBeforeLiveTests : IAsyncLifetime
{
    private readonly string _dir;
    private readonly List<Stream> _clients = new();
    private readonly List<TrackedVideo> _videos = new();
    private readonly FakeCameraCaptureSourceFactory _cameras = new(61, 62, 63);
    private readonly StreamService _service;
    private readonly View _view = new();
    private readonly StreamSessionController _session;
    private readonly FakeAudioCaptureSource _mic = new(AudioEndpointRole.Microphone);
    private int _launches;
    private bool _failLaunch;
    private bool _staticScreen;
    private FakeAudioCaptureSource? _chosenMic;

    public PreviewBeforeLiveTests()
    {
        StreamKeyStore.ResetForTests();
        File.Delete(ConfigurationService.ConfigFilePath);
        var enumerator = new SimulatedCameraDeviceEnumerator();
        enumerator.Add(Device("sim-cam", CameraDeviceKind.Webcam));
        enumerator.Add(Device("sim-phone", CameraDeviceKind.Phone));
        _service = new StreamService(
            info =>
            {
                Interlocked.Increment(ref _launches);
                if (_failLaunch) throw new InvalidOperationException("launch failed");
                MockHardwareHarness.ConnectCapturePipes(info, _clients);
                return MockHardwareHarness.CreateIdleProcess();
            },
            new CameraDeviceHub(enumerator, new SimulatedCameraHotPlugWatcher()),
            _cameras)
        {
            FfmpegPath = MockHardwareHarness.CreateStubFfmpeg(out _dir),
            GracefulQuitDeadline = TimeSpan.FromMilliseconds(200),
            ForcedExitDeadline = TimeSpan.FromSeconds(2),
            DrainDeadline = TimeSpan.FromMilliseconds(200)
        };
        _session = new StreamSessionController(_service, new PreferencesSession(), _view, () => true);
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await MockHardwareHarness.DisposeQuietly(_service, clients: _clients, dir: _dir);
        StreamKeyStore.ResetForTests();
        File.Delete(ConfigurationService.ConfigFilePath);
    }

    [Fact(Timeout = 20000)]
    public async Task Preview_ShowsScreenWithoutOutput_AndIsNotLive()
    {
        var changes = 0;
        _service.StatusChanged += _ => changes++;
        _service.Replay.Enable(30);
        var generation = _service.Generation;
        var config = Config();
        config.StreamKey = string.Empty; // Preview does not wait for a valid setup.

        await PreviewAsync(Source(), config);
        await WaitFor(() => Shows(6));
        await Task.Delay(100);

        Assert.True(_session.IsPreviewing);
        Assert.Equal(StreamStatus.Stopped, _service.Status);
        Assert.Equal(generation, _service.Generation);
        Assert.Equal(0, changes);
        Assert.Equal(0, _launches);
        Assert.False(_service.Lanes.AnyBusy);
        Assert.False(_session.IsActive);
        Assert.False(_session.IsBusy);
        Assert.False(_session.BlocksUpdate);
        Assert.Equal(0, _service.Replay.BufferedBytes);
        Assert.Equal(0, _mic.Generation);
    }

    [Theory(Timeout = 20000)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GoLive_ContinuesTheSameCapture(bool staticScreen)
    {
        _staticScreen = staticScreen;
        _chosenMic = new FakeAudioCaptureSource(AudioEndpointRole.Microphone);
        var source = Source();
        await PreviewAsync(source);
        await WaitFor(() => Shows(6));
        var blanked = false;
        _service.Preview.Changed += () => blanked |= !_service.Preview.TryCopyLatest(new byte[256], out _, out _);

        await _session.StartAsync(Config(), source, default);

        Assert.Equal(StreamStatus.Running, _service.Status);
        Assert.False(_service.IsPreviewing);
        Assert.Equal(6, (await ReadFrame())[0]);
        Assert.False(blanked);
        var video = Assert.Single(_videos);
        Assert.Equal(1, video.Inner.Generation);
        Assert.False(video.Disposed);
        Assert.Equal(0, _mic.Generation);
        Assert.Equal(1, _chosenMic.Generation);

        await _session.StopAsync();
        await _session.PreviewSettled;
        Assert.True(video.Disposed);
        Assert.True(_session.IsPreviewing);
        Assert.Equal(2, _videos.Count);
        await WaitFor(() => Shows(6));
    }

    [Fact(Timeout = 20000)]
    public async Task GoLive_NeverReusesAnotherSource_WhenTheNewOneFails()
    {
        await PreviewAsync(Source());
        var broken = new CaptureSourceChoice(8, 8, (_, _) => throw new InvalidOperationException("no source"));
        await PreviewAsync(broken);
        Assert.True(_videos[0].Disposed);
        Assert.Equal(StreamSessionController.PreviewFailedMessage, _view.ActivityText);

        await _session.StartAsync(Config(), broken, default);
        Assert.Equal(0, _launches);
        Assert.Equal(StreamStatus.Stopped, _service.Status);
    }

    [Fact(Timeout = 20000)]
    public async Task GoLive_KeepsThePreviewedCanvasSize()
    {
        var identity = new object();
        var source = Source() with { Identity = identity };
        await PreviewAsync(source);
        await WaitFor(() => Shows(6));

        var config = Config();
        await _session.StartAsync(config, source with { Width = 16, Height = 16 }, default);

        Assert.Equal(8, config.CaptureWidth);
        Assert.Equal(8, config.CaptureHeight);
        Assert.Single(_videos);
    }

    [Fact(Timeout = 20000)]
    public async Task CarriedFrame_IsComposedFromTheOriginal()
    {
        var session = new CaptureSession(new TrackedVideo(true), null, null);
        Assert.True(await _service.StartPreviewAsync(session, 16, 8));
        await WaitFor(() => _service.Preview.TryGetLatest(out _, out _, out _));

        await _service.StartAsync(Config(), captureSession: session, ownsCaptureSession: true);

        Assert.Equal(6, (await ReadFrame())[0]);
    }

    [Fact(Timeout = 20000)]
    public async Task Camera_IsLiveInPreview_AndStaysOpenThroughGoLive()
    {
        _service.Layouts.Apply(NamedLayoutKind.Camera);
        var source = Source();
        await PreviewAsync(source);
        await WaitFor(() => Shows(61));

        await _session.StartAsync(Config(), source, default);

        Assert.Equal(61, (await ReadFrame())[0]);
        Assert.False(Assert.Single(_cameras.Opened).IsClosed);
    }

    [Fact(Timeout = 20000)]
    public async Task PhoneCamera_AddedDuringPreview_Shows()
    {
        await PreviewAsync(Source());
        await WaitFor(() => Shows(6));

        var phone = _service.Layers.AddFromSource(SourceKind.YourPhone);
        Assert.True(CameraLayerBinder.TryBindFromHub(phone, _service.Cameras, CameraDeviceKind.Phone));
        _service.Layers.SetGeometry(phone.Id, 0, 0, 1, 1);
        _service.Layers.NotifyMutated();

        await WaitFor(() => phone.HasLiveCapture && Shows(61));
    }

    [Fact(Timeout = 20000)]
    public async Task BrowserPhone_ShowsInPreview_AndIsHiddenWithIt()
    {
        var feed = _service.PhoneCamera.Feed;
        var device = PhoneCameraFeed.Describe(64, 48);
        _service.Cameras.SetExtraDevice(device);
        var phone = _service.Layers.AddFromSource(SourceKind.YourPhone);
        CameraLayerBinder.BindListedDevice(phone, device, device.Modes[0]);
        Assert.Equal(PhoneCameraFeed.DeviceId, phone.BoundDeviceId);
        await PreviewAsync(Source());
        await WaitFor(() => feed.IsInUse);

        var jpeg = ReplayJpeg.EncodeBgra(ReplayJpeg.SolidBgra(64, 48, 10, 200, 30), 64, 48);
        await WaitFor(() => feed.Accept(jpeg, feed.Epoch, out _, out _) == PhoneCameraFeed.Result.Accepted
            && phone.HasLiveCapture);

        _session.TurnPrivacyOff();
        Assert.True(feed.IsHidden);
        await WaitFor(() => !feed.IsInUse);
    }

    [Fact(Timeout = 20000)]
    public async Task Hide_WhileSwitchingSources_StaysHidden()
    {
        var first = new TrackedVideo(false) { StopGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously) };
        Assert.True(await _service.StartPreviewAsync(new CaptureSession(first, null, null)));
        var second = new TrackedVideo(false);
        var switching = _service.StartPreviewAsync(new CaptureSession(second, null, null));

        _service.PrivacyOff();
        first.StopGate.SetResult();

        Assert.False(await switching);
        Assert.True(second.Disposed);
        Assert.True(_service.Preview.IsPrivacyCoverVisible);
    }

    [Fact(Timeout = 20000)]
    public async Task FailedPreview_IsRetriedAfterAStream()
    {
        var fail = true;
        var working = Source();
        var source = new CaptureSourceChoice(8, 8, (c, m) =>
            fail ? throw new InvalidOperationException("busy") : working.Create(c, m));
        await PreviewAsync(source);
        Assert.True(_session.PreviewUnavailable);

        fail = false;
        await _session.StartAsync(Config(), source, default);
        await _session.StopAsync();
        await _session.PreviewSettled;
        Assert.True(_service.IsPreviewing);
        Assert.False(_session.PreviewUnavailable);
    }

    [Fact(Timeout = 20000)]
    public async Task Hide_InPreview_ReleasesDevices_AndHoldsUntilGoLive()
    {
        _service.Layouts.Apply(NamedLayoutKind.Camera);
        var source = Source();
        await PreviewAsync(source);
        await WaitFor(() => Shows(61));

        _session.TurnPrivacyOff();
        Assert.True(_service.Preview.IsPrivacyCoverVisible);
        Assert.False(_session.IsBusy);
        await WaitFor(() => _videos[0].Disposed && _cameras.Opened[0].IsClosed);

        await PreviewAsync(source);
        await PreviewAsync(Source());
        Assert.Single(_videos);
        Assert.True(_service.Preview.IsPrivacyCoverVisible);
        Assert.False(await _service.StartPreviewAsync(new CaptureSession(new TrackedVideo(false), null, null)));

        await _session.StartAsync(Config(), source, default);
        Assert.Equal(StreamStatus.Running, _service.Status);
        Assert.False(_service.Preview.IsPrivacyCoverVisible);

        _session.TurnPrivacyOff();
        await _session.StopInFlight;
        await _session.PreviewSettled;
        Assert.Equal(StreamStatus.Stopped, _service.Status);
        Assert.False(_service.IsPreviewing);
        Assert.True(_service.Preview.IsPrivacyCoverVisible);
    }

    [Fact(Timeout = 20000)]
    public async Task Hide_WhileStartingFromPreview_LaunchesNothing()
    {
        var probe = new StreamSessionControllerTests.HeldProbe();
        _service.EncoderProbe = new FfmpegProbe(probe);
        var source = Source();
        await PreviewAsync(source);
        var config = Config();
        config.ResolvedFfmpegEncoder = null;

        var start = _session.StartAsync(config, source, default);
        await probe.Entered.Task;
        _session.TurnPrivacyOff();
        probe.Release.TrySetResult();
        await start;
        await _session.StopInFlight;
        await _session.PreviewSettled;

        Assert.Equal(0, _launches);
        Assert.True(_videos.Single().Disposed);
        Assert.True(_service.Preview.IsPrivacyCoverVisible);
        Assert.False(_service.IsPreviewing);
    }

    [Fact(Timeout = 20000)]
    public async Task FailedGoLive_ReturnsToPreview()
    {
        var source = Source();
        await PreviewAsync(source);
        _failLaunch = true;

        await _session.StartAsync(Config(), source, default);
        await _session.PreviewSettled;

        Assert.Equal(StreamStatus.Failed, _service.Status);
        Assert.True(_videos[0].Disposed);
        Assert.True(_service.IsPreviewing);
        await WaitFor(() => Shows(6));
    }

    [Fact(Timeout = 20000)]
    public async Task ChangingOrClearingSource_ReleasesTheOldOne()
    {
        await PreviewAsync(Source());
        await PreviewAsync(Source());
        Assert.True(_videos[0].Disposed);
        Assert.False(_videos[1].Disposed);

        await PreviewAsync(null);
        Assert.True(_videos[1].Disposed);
        Assert.False(_service.IsPreviewing);
        Assert.False(_service.Preview.IsPrivacyCoverVisible);
        Assert.False(_service.Preview.TryGetLatest(out _, out _, out _));
    }

    [Fact(Timeout = 20000)]
    public async Task ClosedWindow_EndsPreviewQuietly()
    {
        var source = Source();
        await PreviewAsync(source);
        await WaitFor(() => Shows(6));

        _videos[0].Inner.CloseSource();
        await WaitFor(() => _videos[0].Disposed);
        await PreviewAsync(source);

        Assert.Single(_videos);
        Assert.Equal(StreamStatus.Stopped, _service.Status);
        Assert.False(_service.Preview.IsPrivacyCoverVisible);
        Assert.NotNull(_service.LastPreviewFailure);
    }

    [Theory(Timeout = 20000)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Close_ReleasesScreenAndCamera(bool dispose)
    {
        _service.Layouts.Apply(NamedLayoutKind.Camera);
        await PreviewAsync(Source());
        await WaitFor(() => Shows(61));

        if (dispose) await _service.DisposeAsync();
        else await _service.StopAsync();

        Assert.True(_videos[0].Disposed);
        Assert.True(_cameras.Opened[0].IsClosed);
        Assert.False(_service.IsPreviewing);
    }

    private static StreamConfig Config() => MockHardwareHarness.CaptureConfig(8, 8);

    private static CameraDeviceInfo Device(string id, CameraDeviceKind kind) => new(
        id, id, kind, IsUvcClassCompliant: true,
        Modes: new[] { new CameraCaptureMode(8, 8, 30, "YUY2") }, VendorHonestyNote: string.Empty);

    private CaptureSourceChoice Source() => new(8, 8, (_, _) =>
    {
        var video = new TrackedVideo(_staticScreen);
        _videos.Add(video);
        return new CaptureSession(video, _mic, null);
    })
    {
        CreateAudio = _ => (_chosenMic, null)
    };

    private async Task PreviewAsync(CaptureSourceChoice? source, StreamConfig? config = null)
    {
        _session.CheckReadiness(config ?? Config(), source);
        await _session.PreviewSettled;
    }

    private bool Shows(byte blue) => _service.Preview.TryGetLatest(out var frame, out _, out _) && frame[0] == blue;

    private async Task<byte[]> ReadFrame()
    {
        var frame = new byte[8 * 8 * 4];
        Assert.Equal(frame.Length, await PipeTestIo.ReadExactAsync(_clients[0], frame, TimeSpan.FromSeconds(5)));
        return frame;
    }

    private static async Task WaitFor(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(6);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "Timed out waiting.");
            await Task.Delay(10);
        }
    }

    private sealed class TrackedVideo(bool isStatic) : IVideoCaptureSource
    {
        public FakeVideoCaptureSource Inner { get; } = new(8, 8, 6, 7, 8,
            isStatic ? TimeSpan.FromMinutes(5) : TimeSpan.FromMilliseconds(10));
        public volatile bool Disposed;
        public TaskCompletionSource? StopGate;
        public string DisplayName => Inner.DisplayName;
        public int Width => Inner.Width;
        public int Height => Inner.Height;
        public int Generation => Inner.Generation;
        public bool IsClosed => Inner.IsClosed;
        public event Action? SourceClosed { add => Inner.SourceClosed += value; remove => Inner.SourceClosed -= value; }
        public event Action<int, int>? SizeChanged { add => Inner.SizeChanged += value; remove => Inner.SizeChanged -= value; }

        public Task StartAsync(BoundedSampleQueue<VideoFrameSample> sink, PrivacyGate privacy, CopyAccounting copies,
            CancellationToken cancellationToken) => Inner.StartAsync(sink, privacy, copies, cancellationToken);
        public async Task StopAsync()
        {
            if (StopGate is not null) await StopGate.Task;
            await Inner.StopAsync();
        }
        public async ValueTask DisposeAsync()
        {
            await StopAsync();
            Disposed = true;
        }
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
