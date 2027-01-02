using System.Diagnostics;
using System.Text;
using PulseCast.App.Capture;
using PulseCast.App.Models;
using PulseCast.App.Services;
using PulseCast.App.Tests.Fakes;
using PulseCast.App.Validation;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Separate vertical recording on the Also send to lane.</summary>
[Collection(VerticalRecordingCollection.Name)]
public sealed class VerticalRecordingTests : IDisposable
{
    private const string StubEncoder = "h264_nvenc";
    private const string QuitOnQ = "/c choice /c q /n > nul & exit 0";
    private const string IgnoreQuit = "/c ping 127.0.0.1 -n 60 > nul";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pulsecast-vrec-" + Guid.NewGuid().ToString("N"));
    private readonly string _stub;
    private readonly List<Stream> _clients = new();

    public VerticalRecordingTests()
    {
        Directory.CreateDirectory(_dir);
        _stub = Path.Combine(_dir, "ffmpeg.exe");
        File.WriteAllText(_stub, "stub");
    }

    public void Dispose()
    {
        foreach (var client in _clients)
        {
            PipeTestIo.Close(client);
        }

        try { Directory.Delete(_dir, recursive: true); } catch { /* ignore */ }
    }

    [Fact]
    public void Validate_RecordOnSecondLane_NeedsNoUrlOrKey()
    {
        var config = Config();
        Assert.True(StreamConfigValidator.TryValidate(config, out var error), error);

        config.Destination = OutputDestination.RecordToThisPc;
        config.StreamKey = string.Empty;
        Assert.True(StreamConfigValidator.TryValidate(config, out error), error);
    }

    [Fact]
    public void LaneConfig_RecordsPortraitToItsOwnFile_WithTheSharedEncoder()
    {
        var config = Config();
        config.RecordLocally = true;
        config.AlsoServerUrl = "rtmp://localhost/leftover";
        config.AlsoStreamKey = "leftover-dummy-key";

        var lane = DualOutput.BuildAlsoLaneConfig(config, new VerticalCanvas());
        var args = FfmpegCommandBuilder.BuildArgumentList(lane).ToList();

        Assert.True(lane.RecordLocally);
        Assert.NotEqual(config.LocalRecordingPath, lane.LocalRecordingPath);
        Assert.Equal(_dir, Path.GetDirectoryName(lane.LocalRecordingPath));
        Assert.Equal(string.Empty, lane.StreamKey);
        Assert.Equal(string.Empty, lane.ServerUrl);
        Assert.Equal(StubEncoder, args[args.IndexOf("-c:v") + 1]);
        Assert.Contains("testsrc2=size=1080x1920:rate=30", args);
        Assert.Equal(new[] { "-f", "mp4", lane.LocalRecordingPath! }, args.TakeLast(3));
        Assert.DoesNotContain("tee", args);

        // The landscape copy keeps its escaped tee output.
        var primary = FfmpegCommandBuilder.BuildArgumentList(config).ToList();
        Assert.Contains("tee", primary);
        Assert.EndsWith(FfmpegCommandBuilder.NormalizeTeeTarget(config.LocalRecordingPath!), primary[^1]);
    }

    [Fact]
    public void NewFilePath_NeverReusesAnExistingOrLandscapeFile()
    {
        var now = new DateTime(2027, 1, 2, 3, 4, 5);
        var landscape = Path.Combine(_dir, "vertical-20270102-030405.mp4");
        File.WriteAllText(Path.Combine(_dir, "vertical-20270102-030405-2.mp4"), "old");

        Assert.Equal(
            Path.Combine(_dir, "vertical-20270102-030405-3.mp4"),
            VerticalRecording.NewFilePath(landscape, now));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("relative.mp4")]
    [InlineData("C:\\bad|name\\a.mp4")]
    public void FolderFor_UnusablePath_UsesDefaultFolder(string? path)
    {
        Assert.Equal(
            Path.GetDirectoryName(LocalRecordingPaths.DefaultRecordingPath()),
            VerticalRecording.FolderFor(path));
    }

    [Fact(Timeout = 20000)]
    public async Task Stop_LetsRecorderFinish_AndReportsTheSavedFile()
    {
        List<string>? laneArgs = null;
        await using var service = Service(args =>
        {
            if (!IsVertical(args)) return Stub(QuitOnQ);
            laneArgs = args;
            File.WriteAllText(args[^1], "video");
            return Stub(QuitOnQ);
        }, TimeSpan.FromSeconds(10));

        var config = Config();
        config.LocalRecordingPath = Path.Combine(_dir, "new-folder", "main.mp4");
        await service.StartAsync(config);

        Assert.Equal(StreamStatus.Running, service.Lanes.Also!.Status);
        Assert.Equal(StubEncoder, laneArgs![laneArgs.IndexOf("-c:v") + 1]);
        Assert.Equal(service.LastVerticalRecordingPath, laneArgs[^1]);

        await service.StopAsync();
        Assert.Equal(StreamStatus.Stopped, service.Status);
        Assert.Contains("Saved to " + laneArgs[^1], service.Lanes.Also!.StatusLine());
    }

    [Fact(Timeout = 20000)]
    public async Task Stop_ForcedKill_DoesNotClaimASavedFile()
    {
        await using var service = Service(args =>
        {
            if (IsVertical(args)) File.WriteAllText(args[^1], "video");
            return Stub(IgnoreQuit);
        }, TimeSpan.FromMilliseconds(100));

        await service.StartAsync(Config());
        await service.StopAsync();

        Assert.Contains("may be incomplete", service.Lanes.Also!.StatusLine());
    }

    [Fact(Timeout = 20000)]
    public async Task UnwritableFolder_FailsOnlyTheVerticalLane()
    {
        var blocker = Path.Combine(_dir, "blocker");
        File.WriteAllText(blocker, "file");
        var launches = 0;
        await using var service = Service(_ =>
        {
            Interlocked.Increment(ref launches);
            return Stub(QuitOnQ);
        });
        service.TransientDisconnectOverride = _ => true;

        var config = Config();
        config.LocalRecordingPath = Path.Combine(blocker, "main.mp4");
        await service.StartAsync(config);
        await WaitFor(() => service.Lanes.Also!.Status == StreamStatus.Failed);

        Assert.Equal(VerticalRecording.StartFailedMessage, service.Lanes.Also!.LastFailure);
        Assert.Equal(StreamStatus.Running, service.Lanes.Primary.Status);
        Assert.Equal(StreamStatus.Running, service.Status);
        Assert.Equal(1, launches);
    }

    [Fact(Timeout = 20000)]
    public async Task RecorderFailure_IsNotRelaunched_AndLeavesPrimaryRunning()
    {
        var launches = 0;
        await using var service = Service(args =>
        {
            Interlocked.Increment(ref launches);
            return Stub(IsVertical(args) ? "/c exit 1" : QuitOnQ);
        });
        service.TransientDisconnectOverride = _ => true;

        await service.StartAsync(Config());
        await WaitFor(() => service.Lanes.Also!.Status == StreamStatus.Failed);

        Assert.Equal(StreamStatus.Running, service.Lanes.Primary.Status);
        Assert.Equal(2, launches);
    }

    [Fact(Timeout = 25000)]
    public async Task Capture_FeedsVerticalAfterPrimaryFails_HonorsPrivacy_AndCleansPipes()
    {
        var pipes = new Dictionary<string, Stream>();
        var paths = new List<string>();
        Process? primary = null;
        await using var service = Service(args =>
        {
            foreach (var arg in args.Where(a => a.StartsWith(@"\\.\pipe\", StringComparison.Ordinal)))
            {
                paths.Add(arg);
                var client = PipeTestIo.Connect(arg);
                _clients.Add(client);
                pipes[arg.Split('-')[1]] = client;
            }

            var process = Stub(IgnoreQuit);
            if (!IsVertical(args)) primary = process;
            return process;
        }, TimeSpan.FromMilliseconds(100));

        await using var video = new FakeVideoCaptureSource(64, 36, 10, 20, 30);
        await using var session = new CaptureSession(video, null, null);
        await service.StartAsync(CaptureConfig(), captureSession: session);
        Assert.Equal(StreamStatus.Running, service.Status);

        var landscape = new byte[64 * 36 * 4];
        var portrait = new byte[1080 * 1920 * 4];
        Assert.Equal(landscape.Length, await PipeTestIo.ReadExactAsync(pipes["v"], landscape, PipeTestIo.DefaultReadTimeout));
        Assert.Equal(portrait.Length, await PipeTestIo.ReadExactAsync(pipes["vv"], portrait, PipeTestIo.DefaultReadTimeout));

        primary!.Kill(entireProcessTree: true);
        PipeTestIo.Close(pipes["v"]);
        PipeTestIo.Close(pipes["a"]);
        await WaitFor(() => service.Lanes.Primary.Status == StreamStatus.Failed);
        Assert.Equal(StreamStatus.Running, service.Lanes.Also!.Status);

        // Turning the preview toggle off must not stop the recording's frames.
        service.Vertical.Enabled = false;
        Assert.Equal(portrait.Length, await PipeTestIo.ReadExactAsync(pipes["vv"], portrait, PipeTestIo.DefaultReadTimeout));

        service.PrivacyOff();
        Assert.True(service.VerticalPreview.IsPrivacyCoverVisible);
        var afterPrivacy = 0L;
        var drain = Task.Run(async () =>
        {
            var buffer = new byte[1 << 16];
            try
            {
                int n;
                while ((n = await pipes["vv"].ReadAsync(buffer)) > 0) Interlocked.Add(ref afterPrivacy, n);
            }
            catch (Exception) { /* closed */ }
        });
        await Task.Delay(500);
        // At most the one frame already being written can still arrive.
        Assert.True(Interlocked.Read(ref afterPrivacy) <= portrait.Length);

        await service.StopAsync();
        await drain.WaitAsync(TimeSpan.FromSeconds(5));
        foreach (var path in paths)
        {
            Assert.ThrowsAny<Exception>(() => PipeTestIo.Connect(path, timeoutMs: 200));
        }
    }

    [Fact(Timeout = 25000)]
    public async Task PrimaryReconnect_GetsNewPipes_AndKeepsTheRecorder()
    {
        var pipes = new System.Collections.Concurrent.ConcurrentDictionary<string, Stream>();
        Process? primary = null;
        var recorderLaunches = 0;
        await using var service = Service(args =>
        {
            foreach (var arg in args.Where(a => a.StartsWith(@"\\.\pipe\", StringComparison.Ordinal)))
            {
                var client = PipeTestIo.Connect(arg, timeoutMs: 2000);
                lock (_clients) _clients.Add(client);
                pipes[arg.Split('-')[1]] = client;
            }

            var process = Stub(IgnoreQuit);
            if (IsVertical(args)) Interlocked.Increment(ref recorderLaunches);
            else primary = process;
            return process;
        }, TimeSpan.FromMilliseconds(100));
        service.TransientDisconnectOverride = _ => true;
        service.RepublishBackoff = TimeSpan.Zero;

        await using var video = new FakeVideoCaptureSource(64, 36, 10, 20, 30);
        await using var mic = new FakeAudioCaptureSource(AudioEndpointRole.Microphone);
        await using var session = new CaptureSession(video, mic, null);
        await service.StartAsync(CaptureConfig(), captureSession: session);
        Assert.Equal(StreamStatus.Running, service.Status);

        foreach (var key in new[] { "vv", "va", "a" }) Drain(pipes[key]);
        var landscape = new byte[64 * 36 * 4];
        // Capture both old clients before the kill. The reconnect can replace them in
        // the dictionary at once, and closing a new client would stall its connect.
        var oldVideo = pipes["v"];
        var oldAudio = pipes["a"];
        Assert.Equal(landscape.Length, await PipeTestIo.ReadExactAsync(oldVideo, landscape, PipeTestIo.DefaultReadTimeout));

        primary!.Kill(entireProcessTree: true);
        PipeTestIo.Close(oldVideo);
        PipeTestIo.Close(oldAudio);
        await WaitFor(
            () => !ReferenceEquals(pipes["v"], oldVideo)
                  && service.Lanes.Primary.Status == StreamStatus.Running,
            () => $"Pipe replaced: {!ReferenceEquals(pipes["v"], oldVideo)}. "
                  + $"Primary: {service.Lanes.Primary.Status}. Vertical: {service.Lanes.Also?.Status}. "
                  + service.LastFailure);

        Drain(pipes["a"]);
        Assert.Equal(landscape.Length, await PipeTestIo.ReadExactAsync(pipes["v"], landscape, PipeTestIo.DefaultReadTimeout));
        Assert.Equal(StreamStatus.Running, service.Lanes.Also!.Status);
        Assert.Equal(1, recorderLaunches);
        await service.StopAsync();
    }

    private static void Drain(Stream stream) => _ = Task.Run(async () =>
    {
        try { await stream.CopyToAsync(Stream.Null); } catch (Exception) { /* closed */ }
    });

    [Fact]
    public void UsesRecordingPath_IncludesVerticalOnlyRecording()
    {
        Assert.True(VerticalRecording.UsesRecordingPath(false, OutputDestination.LocalTest, OutputDestination.RecordToThisPc));
        Assert.False(VerticalRecording.UsesRecordingPath(false, OutputDestination.LocalTest, DualOutput.Off));
    }

    [Fact(Timeout = 25000)]
    public async Task StalledRecorder_IsEnded_AndLandscapeContinues()
    {
        var pipes = new Dictionary<string, Stream>();
        await using var service = Service(args =>
        {
            foreach (var arg in args.Where(a => a.StartsWith(@"\\.\pipe\", StringComparison.Ordinal)))
            {
                var client = PipeTestIo.Connect(arg);
                _clients.Add(client);
                pipes[arg.Split('-')[1]] = client;
            }

            var process = Stub(IgnoreQuit);
            if (IsVertical(args))
            {
                // A real process releases its pipes when it dies.
                process.Exited += (_, _) =>
                {
                    PipeTestIo.Close(pipes["vv"]);
                    PipeTestIo.Close(pipes["va"]);
                };
            }

            return process;
        }, TimeSpan.FromMilliseconds(100));
        service.VerticalStallLimit = TimeSpan.FromMilliseconds(500);

        await using var video = new FakeVideoCaptureSource(64, 36, 10, 20, 30);
        await using var session = new CaptureSession(video, null, null);
        await service.StartAsync(CaptureConfig(), captureSession: session);

        // Read landscape only, so the vertical write blocks.
        var landscape = new byte[64 * 36 * 4];
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (service.Lanes.Also!.Status != StreamStatus.Failed && DateTime.UtcNow < deadline)
        {
            Assert.Equal(landscape.Length, await PipeTestIo.ReadExactAsync(pipes["v"], landscape, PipeTestIo.DefaultReadTimeout));
        }

        Assert.Equal(VerticalRecording.StalledMessage, service.Lanes.Also!.LastFailure);
        Assert.Equal(StreamStatus.Running, service.Lanes.Primary.Status);
        Assert.Equal(landscape.Length, await PipeTestIo.ReadExactAsync(pipes["v"], landscape, PipeTestIo.DefaultReadTimeout));
    }

    [Fact(Timeout = 20000)]
    public async Task Bridge_FeedsLandscapeVideo_BeforeTheVerticalClientConnects()
    {
        await using var video = new FakeVideoCaptureSource(16, 8, 1, 2, 3);
        await using var session = new CaptureSession(video, null, null);
        await session.StartAsync(CancellationToken.None);
        await using var bridge = new CapturePipeBridge(
            session, 16, 8, layers: new PreviewLayerGraph(),
            verticalCanvas: new VerticalCanvas(8, 16), publishVertical: true);
        bridge.BeginAccept();

        // Like FFmpeg: connect video and expect data before opening audio.
        var client = PipeTestIo.Connect(bridge.VideoPipePath);
        _clients.Add(client);
        var frame = new byte[16 * 8 * 4];
        Assert.Equal(frame.Length, await PipeTestIo.ReadExactAsync(client, frame, PipeTestIo.DefaultReadTimeout));
    }

    [Fact(Timeout = 20000)]
    public async Task Bridge_ReplacingPipesDuringABlockedWrite_KeepsThePumpRunning()
    {
        await using var video = new FakeVideoCaptureSource(640, 360, 1, 2, 3);
        await using var session = new CaptureSession(video, null, null);
        await session.StartAsync(CancellationToken.None);
        await using var bridge = new CapturePipeBridge(
            session, 640, 360, layers: new PreviewLayerGraph(),
            verticalCanvas: new VerticalCanvas(8, 16), publishVertical: true);
        bridge.BeginAccept();

        var old = PipeTestIo.Connect(bridge.VideoPipePath);
        _clients.Add(old);
        var frame = new byte[640 * 360 * 4];
        Assert.Equal(frame.Length, await PipeTestIo.ReadExactAsync(old, frame, PipeTestIo.DefaultReadTimeout));

        // Read one byte of the next frame, so its write is in progress and stays blocked.
        Assert.Equal(1, await PipeTestIo.ReadExactAsync(old, new byte[1], PipeTestIo.DefaultReadTimeout));
        bridge.ReopenLandscapePipes();

        var next = PipeTestIo.Connect(bridge.VideoPipePath);
        _clients.Add(next);
        Assert.Equal(frame.Length, await PipeTestIo.ReadExactAsync(next, frame, PipeTestIo.DefaultReadTimeout));
    }

    [RealH264MfFact(Timeout = 60000)]
    public async Task RealFfmpeg_Capture_FinishesBothFilesOnStop()
    {
        await using var video = new FakeVideoCaptureSource(320, 180, 10, 120, 200);
        await using var mic = new FakeAudioCaptureSource(AudioEndpointRole.Microphone);
        await using var session = new CaptureSession(video, mic, null);
        await using var service = new StreamService { FfmpegPath = RealH264MfFactAttribute.FfmpegPath };
        var config = CaptureConfig();
        config.Encoder = EncoderLabels.Auto;
        config.ResolvedFfmpegEncoder = null;
        config.Destination = OutputDestination.RecordToThisPc;
        config.RecordLocally = true;
        config.CaptureWidth = 320;
        config.CaptureHeight = 180;

        await service.StartAsync(config, captureSession: session);
        Assert.True(service.Status == StreamStatus.Running, service.LastFailure);
        await Task.Delay(4000);
        Assert.True(service.Lanes.Also!.Status == StreamStatus.Running, service.LastAlsoStderrRedacted);
        await service.StopAsync();

        Assert.True(
            service.Lanes.Also!.StatusLine().Contains("Saved to"),
            service.Lanes.Also.StatusLine() + " " + service.LastAlsoStderrRedacted);
        Assert.Contains("moov", Encoding.ASCII.GetString(File.ReadAllBytes(service.LastVerticalRecordingPath!)));
        Assert.Contains("moov", Encoding.ASCII.GetString(File.ReadAllBytes(config.LocalRecordingPath!)));
    }

    private StreamConfig Config() => new()
    {
        ServerUrl = "rtmp://localhost/live",
        StreamKey = "dummy-key",
        Destination = OutputDestination.LocalTest,
        AlsoSendTo = OutputDestination.RecordToThisPc,
        LocalRecordingPath = Path.Combine(_dir, "main.mp4"),
        Encoder = EncoderLabels.Nvenc,
        ResolvedFfmpegEncoder = StubEncoder,
        BitrateKbps = 2500
    };

    private StreamConfig CaptureConfig()
    {
        var config = Config();
        config.InputKind = CaptureInputKind.WindowsCapture;
        config.CaptureWidth = 64;
        config.CaptureHeight = 36;
        return config;
    }

    private StreamService Service(Func<List<string>, Process> launch, TimeSpan? quit = null) =>
        new(info => launch(info.ArgumentList.ToList()))
        {
            FfmpegPath = _stub,
            AllowEncoderFallback = false,
            GracefulQuitDeadline = quit ?? TimeSpan.FromSeconds(5),
            ForcedExitDeadline = TimeSpan.FromSeconds(2),
            DrainDeadline = TimeSpan.FromMilliseconds(200)
        };

    private static bool IsVertical(List<string> args) =>
        Path.GetFileName(args[^1]).StartsWith(VerticalRecording.FilePrefix, StringComparison.Ordinal);

    private static Process Stub(string arguments) => new()
    {
        StartInfo = new ProcessStartInfo("cmd.exe", arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        },
        EnableRaisingEvents = true
    };

    private static async Task WaitFor(Func<bool> condition, Func<string>? describe = null)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition() && DateTime.UtcNow < deadline) await Task.Delay(20);
        Assert.True(condition(), describe?.Invoke());
    }
}

/// <summary>These tests push full-size portrait frames and run real encoders, which disturbs timing tests.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class VerticalRecordingCollection
{
    public const string Name = "VerticalRecording";
}
