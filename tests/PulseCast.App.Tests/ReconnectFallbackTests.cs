using System.Collections.Concurrent;
using System.Diagnostics;
using PulseCast.App.Capture;
using PulseCast.App.Models;
using PulseCast.App.Services;
using PulseCast.App.Tests.Fakes;
using Xunit;

namespace PulseCast.App.Tests;

[Collection(VerticalRecordingCollection.Name)]
public sealed class ReconnectFallbackTests : IDisposable
{
    private const string Idle = "ping 127.0.0.1 -n 60 > nul";
    private const string EncoderFailed =
        "echo [vost#0:0/h264_qsv @ 0] [enc:h264_qsv @ 0] Error while opening encoder - maybe incorrect parameters 1>&2 & exit -1313558101";
    private readonly string _stub;
    private readonly string _dir;
    private readonly ConcurrentQueue<Launch> _launches = new();

    private sealed record Launch(List<string> Args, Process Process, Dictionary<string, Stream> Pipes)
    {
        public bool Vertical => Args.Any(a => a.Contains("pulsecast-vv-") || a.Contains("second-dummy"));
        public string Encoder => Args[Args.IndexOf("-c:v") + 1];
    }

    public ReconnectFallbackTests() => _stub = MockHardwareHarness.CreateStubFfmpeg(out _dir);

    public void Dispose()
    {
        foreach (var pipe in _launches.SelectMany(l => l.Pipes.Values)) PipeTestIo.Close(pipe);
        MockHardwareHarness.DeleteQuietly(_dir);
    }

    [Fact]
    public void ConnectTimeout_IsRetryable_AndDescribedPlainly()
    {
        Assert.True(FfmpegExitMessage.IsTransientRtmpDisconnect(-138));
        Assert.DoesNotContain("138", FfmpegExitMessage.Describe(-138));
        Assert.False(FfmpegExitMessage.IsTransientRtmpDisconnect(-22));
    }

    [Theory(Timeout = 25000)]
    [InlineData(10)]
    [InlineData(60)]
    public async Task Outage_KeepsRetryingRefusedConnections_UntilTheServerIsBack(int outageSeconds)
    {
        var waited = TimeSpan.Zero;
        await using var service = Service((n, _) =>
            n == 1 ? "exit -10054" : waited < TimeSpan.FromSeconds(outageSeconds) ? "exit -138" : Idle);
        service.RepublishDelay = (delay, _) => { waited += delay; return Task.CompletedTask; };

        await service.StartAsync(MockHardwareHarness.SyntheticConfig(EncoderLabels.Windows, "h264_mf"));
        await WaitFor(() => service.Status == StreamStatus.Failed
            || (waited >= TimeSpan.FromSeconds(outageSeconds) && service.Status == StreamStatus.Running));

        Assert.True(service.Status == StreamStatus.Running, service.LastFailure);
        Assert.True(_launches.Count > 2);
    }

    [Fact(Timeout = 25000)]
    public async Task EndlessOutage_GivesUpAfterTheBudget()
    {
        var waited = TimeSpan.Zero;
        await using var service = Service((n, _) => n == 1 ? "exit -10054" : "exit -138");
        service.RepublishDelay = (delay, _) => { waited += delay; return Task.CompletedTask; };

        await service.StartAsync(MockHardwareHarness.SyntheticConfig(EncoderLabels.Windows, "h264_mf"));
        await WaitFor(() => service.Status == StreamStatus.Failed);

        Assert.Equal(1 + RepublishRetry.DefaultMaxAttempts, _launches.Count);
        Assert.True(waited > TimeSpan.FromSeconds(60));
    }

    [Fact(Timeout = 20000)]
    public async Task ServerThatNeverAnswered_FailsWithoutRetrying()
    {
        await using var service = Service((_, _) => "exit -138");
        await service.StartAsync(MockHardwareHarness.SyntheticConfig(EncoderLabels.Windows, "h264_mf"));
        await WaitFor(() => service.Status == StreamStatus.Failed);
        Assert.Single(_launches);
    }

    [Fact(Timeout = 20000)]
    public async Task RecoveredStream_GetsFreshAttemptsForALaterOutage()
    {
        await using var service = Service((n, _) => n <= 3 ? "echo frame=30& echo progress=end& exit -10054" : Idle);
        service.MaxRtmpRepublishAttempts = 1;
        service.RepublishBackoff = TimeSpan.Zero;
        service.RepublishStableAfter = TimeSpan.Zero;

        await service.StartAsync(MockHardwareHarness.SyntheticConfig(EncoderLabels.Windows, "h264_mf"));
        await WaitFor(() => service.Status == StreamStatus.Failed
            || (_launches.Count == 4 && service.Status == StreamStatus.Running));
        Assert.True(service.Status == StreamStatus.Running, service.LastFailure);
    }

    [Fact(Timeout = 20000)]
    public async Task Reconnect_KeepsTheEarlierCopy_AndRecordsToANewFile()
    {
        var first = Path.Combine(_dir, "copy.mp4");
        static string Target(List<string> args) => args[^1][(args[^1].LastIndexOf(']') + 1)..];
        await using var service = Service((n, args) =>
        {
            if (n == 1) File.WriteAllText(first, "before");
            if (n == 3) File.WriteAllText(Target(args).Replace(@"\'", "'"), "between");
            return n switch { 1 or 3 => "exit -10054", 2 => "exit -138", _ => Idle };
        });
        service.RepublishBackoff = TimeSpan.Zero;
        var config = MockHardwareHarness.SyntheticConfig(EncoderLabels.Windows, "h264_mf");
        config.RecordLocally = true;
        config.LocalRecordingPath = first;

        await service.StartAsync(config);
        await WaitFor(() => _launches.Count == 4 && service.Status == StreamStatus.Running);

        var files = service.RecordingPaths.ToArray();
        Assert.Equal(3, files.Length);
        Assert.Equal(first, files[0]);
        Assert.Matches(@"copy-\d{8}-\d{6}", files[1]);
        Assert.Matches(@"copy-\d{8}-\d{6}", files[2]);
        var targets = _launches.Select(l => Target(l.Args)).ToArray();
        // The refused second attempt wrote nothing, so its name is free to reuse.
        Assert.NotEqual(targets[0], targets[1]);
        Assert.Equal(
            files.Select(FfmpegCommandBuilder.NormalizeTeeTarget),
            new[] { targets[0], targets[2], targets[3] });
        Assert.Equal(files[2], service.ContinuedRecordingPath);
        Assert.Equal(first, config.LocalRecordingPath);
    }

    [Fact(Timeout = 20000)]
    public async Task FallbackAfterReconnect_NamesTheFileInUse()
    {
        await using var service = Service((n, args) =>
        {
            if (n == 3) return Idle;
            var target = args[^1][(args[^1].LastIndexOf(']') + 1)..];
            File.WriteAllText(target.Replace(@"\'", "'"), "video");
            return n == 1 ? "exit -10054" : EncoderFailed;
        });
        service.RepublishBackoff = TimeSpan.Zero;
        var config = Gpu(MockHardwareHarness.SyntheticConfig(EncoderLabels.Windows, "h264_mf"));
        config.RecordLocally = true;
        config.LocalRecordingPath = Path.Combine(_dir, "copy.mp4");

        await service.StartAsync(config);
        await WaitFor(() => _launches.Count == 3 && service.Status == StreamStatus.Running);

        Assert.Equal("h264_mf", _launches.Last().Encoder);
        Assert.Equal(3, service.RecordingPaths.Count);
        Assert.Equal(service.RecordingPaths[2], service.ContinuedRecordingPath);
    }

    [Fact(Timeout = 25000)]
    public async Task SecondDestination_ReconnectsOnNewPipes_WhilePrimaryContinues()
    {
        await using var service = Service((_, _) => Idle);
        service.TransientDisconnectOverride = _ => true;
        service.RepublishBackoff = TimeSpan.Zero;
        await using var session = Session();
        await service.StartAsync(Dual(Capture()), captureSession: session);

        var (primary, second) = (_launches.First(), _launches.Last());
        Drain(primary);
        await second.Pipes["vv"].ReadExactlyAsync(new byte[1]);
        await second.Pipes["va"].ReadExactlyAsync(new byte[1]);

        // The old clients stay open, so the replacement also interrupts a blocked write.
        second.Process.Kill(entireProcessTree: true);
        await WaitFor(() => _launches.Count == 3 && service.Lanes.Also!.Status == StreamStatus.Running);

        var again = _launches.Last();
        Assert.NotEqual(PipePath(second, "vv"), PipePath(again, "vv"));
        Assert.NotEqual(PipePath(second, "va"), PipePath(again, "va"));
        await again.Pipes["vv"].ReadExactlyAsync(new byte[1]);
        await again.Pipes["va"].ReadExactlyAsync(new byte[1]);
        Assert.False(primary.Process.HasExited);
        Assert.Equal(StreamStatus.Running, service.Lanes.Primary.Status);
    }

    [Fact(Timeout = 25000)]
    public async Task BothDestinationsDown_RecoverTogether()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var service = Service((_, _) => Idle);
        service.TransientDisconnectOverride = _ => true;
        service.RepublishDelay = (_, token) => release.Task.WaitAsync(token);
        await using var session = Session();
        await service.StartAsync(Dual(Capture()), captureSession: session);

        foreach (var launch in _launches)
        {
            foreach (var pipe in launch.Pipes.Values) PipeTestIo.Close(pipe);
            launch.Process.Kill(entireProcessTree: true);
        }

        await WaitFor(() => service.Lanes.Primary.Status == StreamStatus.Reconnecting
            && service.Lanes.Also!.Status == StreamStatus.Reconnecting);
        release.SetResult();
        await WaitFor(() => _launches.Count == 4
            && service.Lanes.Primary.Status == StreamStatus.Running
            && service.Lanes.Also!.Status == StreamStatus.Running);
    }

    [Fact(Timeout = 20000)]
    public async Task GpuEncoderFailingAfterPipesOpen_FallsBackToWindows()
    {
        await using var service = Service((_, args) => args.Contains("h264_qsv") ? EncoderFailed : Idle);
        service.AutoRepublishOnRtmpDisconnect = false;
        await using var session = Session();
        await service.StartAsync(Gpu(Capture()), captureSession: session);
        await WaitFor(() => _launches.Count == 2 && service.Status == StreamStatus.Running);

        var (first, second) = (_launches.First(), _launches.Last());
        Assert.Equal("h264_mf", second.Encoder);
        Assert.NotEqual(PipePath(first, "v"), PipePath(second, "v"));
        Assert.True(service.LastEncoderSelection!.FellBack);
        Assert.Equal("h264_mf", service.LastEncoderSelection.FfmpegId);
    }

    [Theory(Timeout = 20000)]
    [InlineData(false, EncoderFailed)]
    [InlineData(true, "echo [tls @ 0] Creating security context failed 1>&2 & exit -1313558101")]
    [InlineData(true, "echo [aost#0:1/aac @ 0] [enc:aac @ 0] Error while opening encoder 1>&2 & exit -22")]
    public async Task OtherFailures_DoNotFallBack(bool allowed, string command)
    {
        await using var service = Service((_, _) => command);
        service.AllowEncoderFallback = allowed;
        await service.StartAsync(Gpu(MockHardwareHarness.SyntheticConfig()));
        await WaitFor(() => service.Status == StreamStatus.Failed);
        Assert.Single(_launches);
    }

    [Fact(Timeout = 20000)]
    public async Task FailedFallback_IsNotRetried()
    {
        await using var service = Service((_, _) => EncoderFailed);
        await service.StartAsync(Gpu(MockHardwareHarness.SyntheticConfig()));
        await WaitFor(() => service.Status == StreamStatus.Failed);
        Assert.Equal(2, _launches.Count);
    }

    [Theory(Timeout = 25000)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GpuEncoderFailingOnBothLanes_FallsBackOnBoth(bool record)
    {
        await using var service = Service((_, args) => args.Contains("h264_qsv") ? EncoderFailed : Idle);
        await using var session = Session();
        var config = Dual(Gpu(Capture()));
        if (record)
        {
            config.AlsoSendTo = OutputDestination.RecordToThisPc;
            config.LocalRecordingPath = Path.Combine(_dir, "main.mp4");
        }

        await service.StartAsync(config, captureSession: session);
        await WaitFor(() => _launches.Count == 4
            && service.Lanes.Primary.Status == StreamStatus.Running
            && service.Lanes.Also!.Status == StreamStatus.Running);
        Assert.All(_launches.Skip(2), l => Assert.Equal("h264_mf", l.Encoder));
    }

    private StreamService Service(Func<int, List<string>, string> command) => new(info =>
    {
        var args = info.ArgumentList.ToList();
        var pipes = args.Where(a => a.StartsWith(@"\\.\pipe\", StringComparison.Ordinal))
            .ToDictionary(a => a.Split('-')[1], a => PipeTestIo.Connect(a, timeoutMs: 2000));
        info.ArgumentList.Clear();
        info.FileName = "cmd.exe";
        info.Arguments = "/c " + command(_launches.Count + 1, args);
        var process = new Process { StartInfo = info, EnableRaisingEvents = true };
        _launches.Enqueue(new Launch(args, process, pipes));
        return process;
    })
    {
        FfmpegPath = _stub,
        GracefulQuitDeadline = TimeSpan.FromMilliseconds(50),
        ForcedExitDeadline = TimeSpan.FromSeconds(2)
    };

    private static CaptureSession Session() => new(
        new FakeVideoCaptureSource(64, 36, 10, 20, 30), new FakeAudioCaptureSource(AudioEndpointRole.Microphone), null);

    private static StreamConfig Capture() => MockHardwareHarness.CaptureConfig(64, 36);

    private static StreamConfig Gpu(StreamConfig config)
    {
        config.Encoder = EncoderLabels.Qsv;
        config.ResolvedFfmpegEncoder = "h264_qsv";
        return config;
    }

    private static StreamConfig Dual(StreamConfig config)
    {
        config.Destination = OutputDestination.LocalTest;
        config.AlsoSendTo = OutputDestination.CustomRtmp;
        config.AlsoServerUrl = "rtmp://localhost/live";
        config.AlsoStreamKey = "second-dummy";
        return config;
    }

    private static string PipePath(Launch launch, string kind) =>
        launch.Args.First(a => a.Contains($"pulsecast-{kind}-"));

    private static void Drain(Launch launch)
    {
        foreach (var pipe in launch.Pipes.Values)
        {
            _ = Task.Run(async () =>
            {
                try { await pipe.CopyToAsync(Stream.Null); } catch (Exception) { /* closed */ }
            });
        }
    }

    private static async Task WaitFor(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (!condition() && DateTime.UtcNow < deadline) await Task.Delay(20);
        Assert.True(condition());
    }
}
