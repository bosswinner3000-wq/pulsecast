using System.Net;
using System.Net.Sockets;
using PulseCast.App.Capture;
using PulseCast.App.Capture.Phone;
using PulseCast.App.Models;
using PulseCast.App.Services;
using PulseCast.App.Tests.Fakes;
using Xunit;

namespace PulseCast.App.Tests;

[Collection("PulseCastConfigFile")]
public class SessionCommandControllerTests : IAsyncLifetime
{
    private readonly string _dir;
    private readonly StreamService _service;
    private readonly StreamSessionController _session;
    private readonly FakeView _view = new();
    private readonly SessionCommandController _commands;

    public SessionCommandControllerTests()
    {
        Clean();
        _service = MockHardwareHarness.CreateIdleService(MockHardwareHarness.CreateStubFfmpeg(out _dir));
        _service.Replay.SaveDirectoryOverride = _dir;
        _service.Replay.MuxerOverride = new StubReplayMp4Muxer();
        _session = new StreamSessionController(_service, new PreferencesSession(), _view, () => true);
        _commands = new SessionCommandController(_service, _session, _view);
        _view.Start = () => _session.StartAsync(_view.Config, null, default);
        _view.SyncReplay = () => _commands.ApplyReplayAndVirtualCamera(_view.ReplayOn, 10, false);
        _session.CheckReadiness(_view.Config, false);
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await MockHardwareHarness.DisposeQuietly(_service, dir: _dir);
        Clean();
    }

    [Fact]
    public void Hotkeys_UseDefaultsForBlanks_AndTurnOffWhenInvalid()
    {
        _commands.ConfigureHotkeys(new StudioHotkeys { Mute = " ", LayoutSwitch = " Ctrl+L " });
        Assert.True(_commands.TryHandleHotkey(HotkeyKey.F8, HotkeyKey.None));
        Assert.True(_service.Mixer.Microphone.IsMuted);
        Assert.Equal(1, _view.MuteSyncs);
        Assert.True(_commands.TryHandleHotkey(HotkeyKey.L, HotkeyKey.Control));
        Assert.Equal(1, _view.LayoutSyncs);
        Assert.Equal(2, _view.UiThreadCalls);

        _commands.ConfigureHotkeys(new StudioHotkeys { Stop = "F9" });
        Assert.False(_commands.TryHandleHotkey(HotkeyKey.F8, HotkeyKey.None));

        _commands.ConfigureHotkeys(new StudioHotkeys());
        _commands.DisableHotkeys();
        Assert.False(_commands.TryHandleHotkey(HotkeyKey.F8, HotkeyKey.None));
    }

    [Fact]
    public async Task RemoteGoLiveAndStop_ReportOutcomes()
    {
        Assert.Null(await Remote("stop"));
        Assert.Null(_commands.Surface.TryBeginCommand("unknown"));

        var invalid = MockHardwareHarness.SyntheticConfig();
        invalid.BitrateKbps = 1;
        _session.CheckReadiness(invalid, false);
        Assert.Contains("not ready", await Remote("go-live"));
        _commands.Surface.GoLive();
        Assert.Equal(0, _view.Starts);

        _session.CheckReadiness(_view.Config, false);
        Assert.Null(await Remote("go-live"));
        Assert.Contains("already starting", await Remote("go-live"));
        Assert.True(_commands.Surface.SnapshotStatus().IsStreaming);

        Assert.Null(await Remote("stop"));
        Assert.False(_session.IsActive);
    }

    [Fact]
    public async Task RemoteGoLive_ReportsCancellationAndFailure()
    {
        var pending = new TaskCompletionSource();
        _view.Start = () => pending.Task;
        var cancelled = Remote("go-live");
        await _session.StopAsync();
        pending.SetResult();
        Assert.Contains("cancelled", await cancelled);

        _view.Start = () => Task.CompletedTask;
        Assert.Contains("could not go live", await Remote("go-live"));
    }

    [Fact]
    public async Task Hotkeys_StartAndStop()
    {
        _commands.ConfigureHotkeys(new StudioHotkeys());
        Assert.True(_commands.TryHandleHotkey(HotkeyKey.F10, HotkeyKey.None));
        Assert.Equal(0, _session.Generation);
        Assert.True(_commands.TryHandleHotkey(HotkeyKey.F9, HotkeyKey.None));
        await _view.LastStart;
        Assert.True(_session.IsActive);
        Assert.True(_commands.TryHandleHotkey(HotkeyKey.F10, HotkeyKey.None));
        await _session.StopInFlight;
        Assert.False(_session.IsActive);
    }

    [Fact]
    public async Task SaveReplay_ReportsResultAndGuardsReentry()
    {
        Assert.Contains("Replay is off", await Remote("save-replay"));
        Assert.Equal(_view.ActivityText, _view.Text);

        _view.ReplayOn = true;
        _service.Replay.Enable(10);
        _service.Replay.AdmitSyntheticSeconds(2);
        using var gate = new ManualResetEventSlim();
        _service.Replay.MuxerOverride = new GatedMuxer(gate);
        var save = _commands.SaveReplayAsync();
        try
        {
            Assert.True(_commands.ReplaySaveInFlight);
            Assert.Contains("already being saved", await Remote("save-replay"));
        }
        finally
        {
            gate.Set();
        }

        Assert.True(await save);
        Assert.False(_commands.ReplaySaveInFlight);
        Assert.StartsWith("Saved replay:", _view.Text);
    }

    [Fact]
    public void Take_AppliesStagedLayout()
    {
        _commands.Take();
        Assert.StartsWith("Studio mode is off", _view.Text);

        _view.StudioModeOn = true;
        _service.Studio.Enable();
        _commands.Take();
        Assert.StartsWith("Nothing is staged", _view.Text);

        _service.Studio.StagePreview("layout:" + NamedLayoutCatalog.Get(NamedLayoutKind.Camera).DisplayName);
        _commands.Take();
        Assert.Equal(NamedLayoutKind.Camera, _service.Layouts.Current);
        Assert.Equal("Took studio preview to program.", _view.ActivityText);
    }

    [Fact]
    public void Take_WithFade_StartsFade_AndHidingEverythingCancelsIt()
    {
        _view.StudioModeOn = true;
        _service.Studio.Enable();
        var look = "layout:" + NamedLayoutCatalog.Get(NamedLayoutKind.Camera).DisplayName;

        _service.Studio.StagePreview(look);
        _commands.Take();
        Assert.Null(_service.Layers.Fade.Current);

        _service.Studio.Transition = StudioTransition.Fade;
        _service.Studio.StagePreview(look);
        _commands.Take();
        Assert.NotNull(_service.Layers.Fade.Current?.ReleasedAt);

        _commands.Surface.SetPrivacyOff(true);
        Assert.Null(_service.Layers.Fade.Current);
        Assert.True(_service.Preview.IsPrivacyCoverVisible);

        _service.Studio.StagePreview(look);
        _commands.Take();
        Assert.Null(_service.Layers.Fade.Current);
    }

    [Fact]
    public void RemotePrivacy_StaysOff()
    {
        _commands.Surface.SetPrivacyOff(true);
        Assert.True(_commands.Surface.SnapshotStatus().PrivacyOff);
        _commands.Surface.SetPrivacyOff(false);
        Assert.True(_service.Preview.IsPrivacyCoverVisible);
        Assert.Equal("Privacy stays off until the next Go live.", _view.ActivityText);
    }

    [Theory(Timeout = 20000)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RemotePrivacy_DuringStartup_CancelsStart_EvenWithAnEarlierCover(bool coverWhileStarting)
    {
        var launches = 0;
        var probe = new StreamSessionControllerTests.HeldProbe();
        var service = new StreamService(_ =>
        {
            Interlocked.Increment(ref launches);
            return MockHardwareHarness.CreateIdleProcess();
        })
        {
            FfmpegPath = Path.Combine(_dir, "ffmpeg.exe"),
            EncoderProbe = new FfmpegProbe(probe)
        };
        try
        {
            var session = new StreamSessionController(service, new PreferencesSession(), _view, () => true);
            var commands = new SessionCommandController(service, session, _view);
            commands.Surface.SetPrivacyOff(true);
            var start = session.StartAsync(MockHardwareHarness.SyntheticConfig(EncoderLabels.Windows), null, default);
            await probe.Entered.Task;
            Assert.False(service.Preview.IsPrivacyCoverVisible);
            if (coverWhileStarting) service.Preview.ShowPrivacyCover();

            commands.Surface.SetPrivacyOff(true);
            probe.Release.TrySetResult();
            await session.StopInFlight;
            await start;

            Assert.Equal(0, launches);
            Assert.Equal(StreamStatus.Stopped, service.Status);
            Assert.True(service.Preview.IsPrivacyCoverVisible);
        }
        finally
        {
            probe.Release.TrySetResult();
            await MockHardwareHarness.DisposeQuietly(service);
        }
    }

    [Fact]
    public void RemoteHost_DispatchesThroughUiThread_AndCleansUp()
    {
        var dispatcher = new FakeDispatcher();
        var host = new RemoteHost(_commands.Surface, () => dispatcher, "127.0.0.1", FreePort());
        Assert.Null(host.Server);
        try
        {
            Assert.Equal("Stop remote", host.Toggle().ButtonText);
            var pairing = host.Pairing!;
            var response = host.Router!.Handle(new LocalLanRequest(
                "GET", "/api/remote/status", "code=" + pairing.PairingCode, Body: null, Host: "127.0.0.1"));
            Assert.Equal(200, response.StatusCode);
            Assert.True(dispatcher.Calls > 0);

            Assert.Equal(RemoteHost.StartLabel, host.Toggle().ButtonText);
            Assert.True(dispatcher.Detached);
            Assert.True(pairing.IsRevoked);
            Assert.Null(host.Router);
            Assert.False(host.Server!.IsRunning);
        }
        finally
        {
            host.Stop();
        }
    }

    [Fact]
    public void RemoteHost_FailedStart_ReleasesDispatcher()
    {
        var blocker = new TcpListener(IPAddress.Loopback, 0) { ExclusiveAddressUse = true };
        blocker.Start();
        try
        {
            var dispatcher = new FakeDispatcher();
            var host = new RemoteHost(_commands.Surface, () => dispatcher, "127.0.0.1", ((IPEndPoint)blocker.LocalEndpoint).Port);
            Assert.Equal("PulseCast Remote did not start.", host.Toggle().Activity);
            Assert.True(dispatcher.Detached);
            Assert.True(host.Pairing!.IsRevoked);
            Assert.Null(host.Router);
        }
        finally
        {
            blocker.Stop();
        }
    }

    private Task<string?> Remote(string action) => _commands.Surface.TryBeginCommand(action)!;

    private static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static void Clean()
    {
        StreamKeyStore.ResetForTests();
        File.Delete(ConfigurationService.ConfigFilePath);
    }

    private sealed class GatedMuxer(ManualResetEventSlim gate) : IReplayMp4Muxer
    {
        public bool TryMux(IReadOnlyList<ReplayJpegFrame> frames, string outputPath, out string? error)
        {
            gate.Wait(TimeSpan.FromSeconds(10));
            return new StubReplayMp4Muxer().TryMux(frames, outputPath, out error);
        }
    }

    private sealed class FakeDispatcher : IUiThreadDispatcher
    {
        public int Calls { get; private set; }
        public bool Detached { get; private set; }

        public T Invoke<T>(Func<T> func)
        {
            Calls++;
            return func();
        }

        public void Detach() => Detached = true;
    }

    private sealed class FakeView : IStreamSessionView, ISessionCommandView
    {
        public StreamConfig Config { get; } = MockHardwareHarness.SyntheticConfig(EncoderLabels.Windows, "h264_mf");
        public Func<Task> Start { get; set; } = () => Task.CompletedTask;
        public Action SyncReplay { get; set; } = () => { };
        public Task LastStart { get; private set; } = Task.CompletedTask;
        public int Starts { get; private set; }
        public bool ReplayOn { get; set; }
        public string Text { get; private set; } = string.Empty;
        public string ActivityText { get; set; } = string.Empty;
        public string CurrentStreamKey => string.Empty;
        public string CurrentAlsoStreamKey => string.Empty;
        public bool IsClosed => false;
        public bool StudioModeOn { get; set; }
        public string? AlsoSendTo => null;
        public int UiThreadCalls { get; private set; }
        public int MuteSyncs { get; private set; }
        public int LayoutSyncs { get; private set; }

        public Task StartStreamAsync()
        {
            Starts++;
            return LastStart = Start();
        }

        public void RunOnUiThread(Action action)
        {
            UiThreadCalls++;
            action();
        }

        public void ShowStatusText(string text) => Text = text;
        public void ShowActivity(string text) => ActivityText = text;
        public void SyncReplayAndVirtualCamera() => SyncReplay();
        public void SyncMute() => MuteSyncs++;
        public void SyncLayout() => LayoutSyncs++;
        public void RefreshSaveReplayState() { }
        public void RefreshLayoutAndStudio() { }
        public void RefreshStudio() { }
        public void SetStartEnabled(bool enabled) { }
        public void SetStopEnabled(bool enabled) { }
        public void SetEditingEnabled(bool enabled) { }
        public void ShowStatus(SessionStatusView view) { }
        public void RefreshReadiness() { }
    }
}
