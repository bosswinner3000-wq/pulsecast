using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using PulseCast.App.Capture;
using PulseCast.App.Models;
using PulseCast.App.Services;
using PulseCast.App.Tests.Fakes;
using Xunit;

namespace PulseCast.Rtmp.Tests;

/// <summary>Recovery through the bundled FFmpeg, driving the engine directly.</summary>
public sealed class StallRecoveryTests : IAsyncLifetime
{
    private readonly ConcurrentQueue<Process> _launches = new();
    private int _secondLaunches;
    private readonly List<IDisposable> _cleanup = [];
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly string _dir = Directory.CreateTempSubdirectory("pulsecast-stall-").FullName;
    private StreamService _service = null!;
    private CaptureSession? _session;

    public Task InitializeAsync()
    {
        var bundle = Path.Combine(AppContext.BaseDirectory, FfmpegLocator.BundleDirectoryName);
        Assert.True(FfmpegLocator.TryResolveBundle(bundle, out var ffmpeg), "No valid FFmpeg bundle beside the tests.");
        _service = new StreamService(info =>
        {
            var process = new Process { StartInfo = info, EnableRaisingEvents = true };
            if (info.ArgumentList.Any(a => a.Contains("pulsecast-vv-"))) Interlocked.Increment(ref _secondLaunches);
            _launches.Enqueue(process);
            return process;
        })
        {
            FfmpegPath = ffmpeg,
            RepublishBackoff = TimeSpan.FromMilliseconds(100),
            GracefulQuitDeadline = TimeSpan.FromSeconds(1)
        };
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        foreach (var c in _cleanup) c.Dispose();
        foreach (var p in _launches)
        {
            try { p.Kill(); } catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        }
        await _service.DisposeAsync();
        if (_session is not null) await _session.DisposeAsync();
        try { Directory.Delete(_dir, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    [BundledFfmpegFact]
    public async Task StaticScreen_Reconnects()
    {
        var server = Server();
        await Start(Config(server.Url), TimeSpan.FromMinutes(5));
        (await Receiving(server)).Drop();
        await Receiving(server, 1);
    }

    [BundledFfmpegFact]
    public async Task FrozenFirstOutput_Reconnects_AndTheSecondContinues()
    {
        var (first, second) = (Server(), Server());
        _service.OutputStallLimit = TimeSpan.FromSeconds(4);
        await Start(Dual(Config(first.Url), second.Url));
        await Receiving(first);
        var b = await Receiving(second);

        Assert.Equal(0, NtSuspendProcess(_launches.First().Handle));
        await Receiving(first, 1);
        var seen = b.VideoCount;
        await Until(() => b.VideoCount > seen + 5, "second stream advancing");
        Assert.False(b.Closed);
        Assert.Single(Publishers(second));
        Assert.Equal(1, Volatile.Read(ref _secondLaunches));
    }

    [BundledFfmpegFact]
    public Task SilentReceiver_WithALocalCopy_IsEndedAndRetried() => SilentReceiver(whip: false);

    [BundledFfmpegFact]
    public Task SilentWhipReceiver_IsEndedAndRetried() => SilentReceiver(whip: true);

    private async Task SilentReceiver(bool whip)
    {
        // Accepts the connection and never answers.
        var silent = new TcpListener(IPAddress.Loopback, 0);
        silent.Start();
        _cleanup.Add(silent);
        var port = ((IPEndPoint)silent.LocalEndpoint).Port;
        var second = Server();
        var config = Dual(Config($"{(whip ? "https" : "rtmp")}://127.0.0.1:{port}/live"), second.Url);
        if (whip)
        {
            config.Destination = OutputDestination.CustomWhip;
        }
        else
        {
            config.RecordLocally = true;
            config.LocalRecordingPath = Path.Combine(_dir, "copy.mp4");
        }

        _service.OutputStallLimit = TimeSpan.FromSeconds(4);
        var started = Stopwatch.StartNew();
        await Start(config);
        var original = silent.AcceptTcpClientAsync();
        await Until(() => original.IsCompleted, "the first connection");
        using var client = await original;
        _cleanup.Add(client);
        // The connection ends only when the stalled encoder exits.
        var ended = client.GetStream().CopyToAsync(Stream.Null);
        var replacement = silent.AcceptTcpClientAsync();
        await Until(() => ended.IsCompleted, "the stalled encoder exiting");
        Assert.True(started.Elapsed >= _service.OutputStallLimit, "FFmpeg exited before the watchdog could act.");

        var b = await Receiving(second);
        var seen = b.VideoCount;
        await Until(() => b.VideoCount > seen + 5, "second stream advancing");
        await Until(() => replacement.IsCompleted, "a reconnect after the stall");
        _cleanup.Add(await replacement);
        Assert.Single(Publishers(second));
        Assert.Equal(1, Volatile.Read(ref _secondLaunches));
    }

    [BundledFfmpegFact]
    public async Task FrozenOutput_LeavesTheLocalCopyPlayable()
    {
        var first = Server();
        var config = Dual(Config(first.Url), Server().Url);
        config.RecordLocally = true;
        config.LocalRecordingPath = Path.Combine(_dir, "copy.mp4");
        _service.OutputStallLimit = TimeSpan.FromSeconds(4);
        await Start(config);
        // One fragment is written per keyframe, every 60 frames.
        await Until(() => Publishers(first) is [{ VideoCount: >= 100 }, ..], "media before the stall");

        Assert.Equal(0, NtSuspendProcess(_launches.First().Handle));
        await Receiving(first, 1);

        var folder = await Windows.Storage.StorageFolder.GetFolderFromPathAsync(_dir);
        Assert.Equal(2, _service.RecordingPaths.Count);
        var source = await folder.GetFileAsync(Path.GetFileName(_service.RecordingPaths[0]));
        var target = await folder.CreateFileAsync("check.mp4");
        var profile = Windows.Media.MediaProperties.MediaEncodingProfile.CreateMp4(
            Windows.Media.MediaProperties.VideoEncodingQuality.Vga);
        var prepared = await new Windows.Media.Transcoding.MediaTranscoder().PrepareFileTranscodeAsync(source, target, profile);
        Assert.True(prepared.CanTranscode, "Windows could not read the local copy: " + prepared.FailureReason);
        await prepared.TranscodeAsync();
        var properties = await target.Properties.GetVideoPropertiesAsync();
        Assert.True(properties.Duration > TimeSpan.FromSeconds(1), $"The local copy lasts {properties.Duration}.");
    }

    private static StreamConfig Config(string url) => new()
    {
        Destination = OutputDestination.CustomRtmp,
        ServerUrl = url,
        StreamKey = "rtmp-ci-dummy-key",
        Encoder = EncoderLabels.Windows,
        ResolvedFfmpegEncoder = "h264_mf",
        BitrateKbps = 1000,
        InputKind = CaptureInputKind.WindowsCapture,
        CaptureWidth = 640,
        CaptureHeight = 360,
        CaptureFrameRate = 30
    };

    private static StreamConfig Dual(StreamConfig config, string url)
    {
        config.AlsoSendTo = OutputDestination.CustomRtmp;
        config.AlsoServerUrl = url;
        config.AlsoStreamKey = "rtmp-ci-dummy-second";
        return config;
    }

    private async Task Start(StreamConfig config, TimeSpan? interval = null)
    {
        _session = new CaptureSession(new FakeVideoCaptureSource(640, 360, 30, 60, 220, interval), new QuietMic(), null);
        await _service.StartAsync(config, captureSession: _session);
        Assert.True(_service.Status == StreamStatus.Running, _service.LastFailure);
    }

    private LocalRtmpServer Server()
    {
        var server = new LocalRtmpServer();
        _cleanup.Add(server);
        return server;
    }

    // Other software on the machine can probe the port, so only publishers count.
    private static RtmpConnection[] Publishers(LocalRtmpServer server) =>
        [.. server.Connections.Where(c => c.PublishName is not null)];

    private async Task<RtmpConnection> Receiving(LocalRtmpServer server, int index = 0)
    {
        await Until(() => Publishers(server) is var all && all.Length > index && all[index].VideoCount >= 10,
            $"media on connection {index + 1}");
        return Publishers(server)[index];
    }

    private async Task Until(Func<bool> done, string what)
    {
        while (!done())
        {
            if (_clock.Elapsed > TimeSpan.FromSeconds(22) || _service.Status == StreamStatus.Failed)
                Assert.Fail($"Gave up waiting for {what}. {_service.Status} ({_launches.Count} launches, {Volatile.Read(ref _secondLaunches)} on the second output) '{_service.LastFailure}' '{_service.LastStderrRedacted}'");
            await Task.Delay(20);
        }
    }

    private sealed class QuietMic : IAudioCaptureSource
    {
        private readonly CancellationTokenSource _cts = new();
        private Task _loop = Task.CompletedTask;

        public AudioEndpointInfo Endpoint { get; } = new("quiet-mic", "Quiet microphone", AudioEndpointRole.Microphone, IsDefault: true);
        public int Generation { get; private set; }
        public bool IsLost => false;
        public event Action? DeviceLost { add { } remove { } }

        public Task StartAsync(BoundedSampleQueue<AudioChunkSample> sink, PrivacyGate privacy, CopyAccounting copies, CancellationToken cancellationToken)
        {
            Generation++;
            _loop = Task.Run(async () =>
            {
                var clock = Stopwatch.StartNew();
                long chunk = 0;
                while (!_cts.IsCancellationRequested)
                {
                    for (; chunk <= clock.ElapsedMilliseconds / 10; chunk++)
                    {
                        var pcm = new byte[CaptureSession.MixQuantumBytes];
                        if (privacy.TryAdmit()) sink.TryEnqueue(new AudioChunkSample(48000, 2, 16, chunk * 100_000, Generation, pcm, pcm.Length));
                    }

                    await Task.Delay(10);
                }
            });
            return Task.CompletedTask;
        }

        public async Task StopAsync()
        {
            _cts.Cancel();
            await _loop;
        }

        public async ValueTask DisposeAsync() => await StopAsync();
    }

    [DllImport("ntdll.dll")]
    private static extern int NtSuspendProcess(IntPtr process);
}
