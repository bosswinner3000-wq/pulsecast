using System.Collections.Concurrent;
using System.Diagnostics;
using PulseCast.App.Models;
using PulseCast.App.Services;
using Xunit;

namespace PulseCast.App.Tests;

public sealed class UniqueRecordingTests : IDisposable
{
    private const string QuitOnQ = "/c choice /c q /n > nul & exit 0";
    private const string TeeMp4 = "[f=mp4:movflags=+faststart:onfail=abort]";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pulsecast-urec-" + Guid.NewGuid().ToString("N"));
    private readonly ConcurrentQueue<string> _launched = new();

    public UniqueRecordingTests()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "ffmpeg.exe"), "stub");
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* ignore */ }
    }

    [Fact(Timeout = 20000)]
    public async Task SecondSession_KeepsTheEarlierFile_AndTheChosenSetting()
    {
        await using var service = Service(_ => QuitOnQ);
        var config = Config();
        var chosen = config.LocalRecordingPath!;

        await service.StartAsync(config);
        await service.StopAsync();
        await service.StartAsync(config);
        await service.StopAsync();

        var files = _launched.ToArray();
        Assert.Equal(2, files.Length);
        Assert.Equal(chosen, files[0]);
        Assert.NotEqual(chosen, files[1]);
        Assert.Matches(@"show-\d{8}-\d{6}\.mp4$", files[1]);
        Assert.Equal("video 1", File.ReadAllText(chosen));
        Assert.Equal(chosen, config.LocalRecordingPath);
        Assert.Equal(files[1], Assert.Single(service.RecordingPaths));
    }

    [Theory(Timeout = 20000)]
    [InlineData("show.mp4")]
    [InlineData(@"O'Brien\show.mp4")]
    public async Task Reconnect_WritesToANewFile(string name)
    {
        await using var service = Service(n => n == 1 ? "/c exit 7" : QuitOnQ);
        var config = Config();
        config.LocalRecordingPath = Path.Combine(_dir, name);
        config.Destination = OutputDestination.LocalTest;
        config.StreamKey = "dummy-key";

        await service.StartAsync(config);
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (_launched.Count < 2 && DateTime.UtcNow < deadline) await Task.Delay(20);
        await service.StopAsync();

        var files = _launched.ToArray();
        Assert.Equal(2, files.Length);
        Assert.NotEqual(files[0], files[1]);
        Assert.Equal("video 1", File.ReadAllText(files[0]));
        Assert.Equal(files, service.RecordingPaths);
    }

    [Fact]
    public void NewFilePath_TimestampsTheDefault_AndSkipsTakenNames()
    {
        var now = new DateTime(2027, 1, 2, 3, 4, 5);
        var standard = LocalRecordingPaths.DefaultRecordingPath();
        Assert.StartsWith(
            Path.Combine(Path.GetDirectoryName(standard)!, "recording-20270102-030405"),
            LocalRecordingPaths.NewFilePath(standard, now));

        var chosen = Path.Combine(_dir, "show.mp4");
        Assert.Equal(chosen, LocalRecordingPaths.NewFilePath(chosen, now));
        File.WriteAllText(chosen, "old");
        File.WriteAllText(Path.Combine(_dir, "show-20270102-030405.mp4"), "old");
        Assert.Equal(Path.Combine(_dir, "show-20270102-030405-2.mp4"), LocalRecordingPaths.NewFilePath(chosen, now));
    }

    [Fact(Timeout = 20000)]
    public async Task VerticalRecording_AvoidsThePrimaryFileBeforeItExists()
    {
        await using var service = Service(_ => QuitOnQ, write: false);
        var config = Config();
        config.LocalRecordingPath = Path.Combine(_dir, "vertical.mp4");
        config.AlsoSendTo = OutputDestination.RecordToThisPc;
        File.WriteAllText(config.LocalRecordingPath, "earlier");

        await service.StartAsync(config);
        var primary = Assert.Single(service.RecordingPaths);
        var vertical = service.LastVerticalRecordingPath;
        await service.StopAsync();

        Assert.NotNull(vertical);
        Assert.NotEqual(primary, vertical);
    }

    private StreamConfig Config() => new()
    {
        ServerUrl = "rtmp://localhost/live",
        Destination = OutputDestination.RecordToThisPc,
        RecordLocally = true,
        LocalRecordingPath = Path.Combine(_dir, "show.mp4"),
        Encoder = EncoderLabels.Windows,
        ResolvedFfmpegEncoder = "h264_mf",
        BitrateKbps = 2500
    };

    private StreamService Service(Func<int, string> command, bool write = true) => new(info =>
    {
        var target = info.ArgumentList[^1];
        var at = target.IndexOf(TeeMp4, StringComparison.Ordinal);
        var path = at >= 0 ? Path.GetFullPath(target[(at + TeeMp4.Length)..].Replace(@"\'", "'")) : target;
        _launched.Enqueue(path);
        if (write) File.WriteAllText(path, "video " + _launched.Count);
        return new Process
        {
            StartInfo = new ProcessStartInfo("cmd.exe", command(_launched.Count))
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            },
            EnableRaisingEvents = true
        };
    })
    {
        FfmpegPath = Path.Combine(_dir, "ffmpeg.exe"),
        AllowEncoderFallback = false,
        TransientDisconnectOverride = code => code == 7,
        RepublishBackoff = TimeSpan.Zero,
        GracefulQuitDeadline = TimeSpan.FromSeconds(5),
        ForcedExitDeadline = TimeSpan.FromSeconds(2),
        DrainDeadline = TimeSpan.FromMilliseconds(200)
    };
}
