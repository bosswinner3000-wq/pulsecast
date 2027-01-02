using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Windows.Forms;
using PulseCast.App.Capture;
using PulseCast.App.Services;
using PulseCast.App.Tests.Fakes;
using PulseCast.App.UI;
using Xunit;

namespace PulseCast.App.Tests;

public sealed class LocalReportsTests : IDisposable
{
    private const string Key = "live_dummy_8f3a91c2";
    private const string Url = "rtmp://ingest.dummyhost.test/app";
    private readonly string _dir = Directory.CreateTempSubdirectory("pc-reports-").FullName;
    private readonly LocalReports _reports;

    public LocalReportsTests() => _reports = new LocalReports(Path.Combine(_dir, "reports"), "1.2.3");

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowLeaky() =>
        throw new InvalidOperationException($"failed {Url}/{Key} bare {Key}",
            new FileNotFoundException(@"C:\Users\someone\secret.txt", @"C:\Users\someone\secret.txt"));

    private static Exception Leaky() => Assert.Throws<InvalidOperationException>(ThrowLeaky);

    private static void AssertClean(string text)
    {
        foreach (var leak in new[] { Key, "dummyhost", "rtmp", "someone", "secret.txt", ".cs", MockHardwareHarness.SecretStreamKey })
        {
            Assert.DoesNotContain(leak, text);
        }
    }

    [Fact]
    public void Crash_KeepsTypesCodesAndMethods_WithoutMessagesOrPaths()
    {
        var ex = Leaky();
        ex.Data["key"] = Key;
        var text = File.ReadAllText(_reports.WriteCrash(new AggregateException(Key, ex), CrashSource.Unhandled)!);
        AssertClean(text);
        using var doc = JsonDocument.Parse(text);
        Assert.Equal("1.2.3", doc.RootElement.GetProperty("version").GetString());
        var exceptions = doc.RootElement.GetProperty("exceptions");
        Assert.Equal(3, exceptions.GetArrayLength());
        Assert.Equal("System.InvalidOperationException", exceptions[1].GetProperty("type").GetString());
        Assert.StartsWith("0x", exceptions[1].GetProperty("hresult").GetString());
        Assert.Contains(nameof(ThrowLeaky), exceptions[1].GetProperty("methods").GetRawText());
    }

    [Fact]
    public void KnownSecrets_AreRedactedEvenInsideAllowedNames()
    {
        _reports.RememberSecrets(nameof(ThrowLeaky));
        Assert.DoesNotContain(nameof(ThrowLeaky), File.ReadAllText(_reports.WriteCrash(Leaky(), CrashSource.UiThread)!));
    }

    [Theory]
    [InlineData(Key)]
    [InlineData(Url)]
    public void Performance_DropsUnknownEncoderText(string encoder)
    {
        var text = File.ReadAllText(_reports.WritePerformance(new PerformanceSummary(encoder, false, double.NaN, double.PositiveInfinity, 1, 2, 3, 0))!);
        AssertClean(text);
        Assert.Contains("unknown", text);
    }

    [Fact]
    public void Storage_IsCappedPerKind_AndNeverThrows()
    {
        var crash = _reports.WriteCrash(Leaky(), CrashSource.Unhandled)!;
        for (var i = 0; i < LocalReports.MaxReportsPerKind + 3; i++)
        {
            _reports.WritePerformance(new PerformanceSummary("h264_nvenc", false, i, 30, 0, 0, 10, 0));
        }

        Assert.Equal(LocalReports.MaxReportsPerKind, Directory.GetFiles(_reports.Folder, "session-*.json").Length);
        Assert.True(File.Exists(crash));

        var written = Enumerable.Range(0, 10).Count(_ => _reports.WriteCrash(Leaky(), CrashSource.UnobservedTask) is not null);
        Assert.Equal(LocalReports.MaxUnobservedReportsPerRun, written);

        var blocked = new LocalReports(Path.Combine(crash, "child"));
        Assert.Null(blocked.WriteCrash(Leaky(), CrashSource.Unhandled));
        Assert.Null(blocked.WritePerformance(new PerformanceSummary(null, false, 1, null, null, null, null, 0)));
    }

    [Fact]
    public void Recorder_SumsDropsAcrossReconnects_AndWaitsForCapture()
    {
        var recorder = new SessionReportRecorder(_reports);
        recorder.Begin(Key, Url);
        recorder.OnStatus(StreamStatus.Starting, null, false);
        recorder.OnStatus(StreamStatus.Running, null, true);
        recorder.Observe(MockHardwareHarness.Snap(60, Url, 0) with { Frame = 30 });
        recorder.Observe(MockHardwareHarness.Snap(30, Url, 5) with { Frame = 60 });
        recorder.ObserveLanes(StreamStatus.Reconnecting, StreamStatus.Stopped);
        recorder.OnStatus(StreamStatus.Reconnecting, null, true);
        recorder.KeepLatency(Latency(100));
        recorder.EncoderStarted();
        recorder.ObserveLanes(StreamStatus.Running, StreamStatus.Stopped);
        recorder.OnStatus(StreamStatus.Running, null, true);
        recorder.Observe(MockHardwareHarness.Snap(20, Key, 8) with { Frame = 60 });
        recorder.OnStatus(StreamStatus.Failed, "h264_nvenc", true);
        Assert.True(recorder.Flush(TimeSpan.FromSeconds(5)));
        Assert.False(Directory.Exists(_reports.Folder));

        recorder.CaptureFinished(new PipelineTelemetry(), new CopyAccounting());
        recorder.OnStatus(StreamStatus.Stopped, "h264_nvenc", false);
        recorder.OnStatus(StreamStatus.Failed, "h264_nvenc", false);
        Assert.True(recorder.Flush(TimeSpan.FromSeconds(5)));

        var text = File.ReadAllText(Assert.Single(Directory.GetFiles(_reports.Folder)));
        AssertClean(text);
        using var doc = JsonDocument.Parse(text);
        Assert.Equal("failed", doc.RootElement.GetProperty("outcome").GetString());
        Assert.Equal(13, doc.RootElement.GetProperty("encoderDroppedFrames").GetInt64());
        Assert.Equal(100, doc.RootElement.GetProperty("p95LatencyMs").GetDouble());
        Assert.Equal(24, doc.RootElement.GetProperty("averageFps").GetDouble()); // 120 frames over 5 seconds
        Assert.Equal(1, doc.RootElement.GetProperty("reconnects").GetInt32());
        Assert.Equal(0, doc.RootElement.GetProperty("captureDroppedFrames").GetInt64());
    }

    private static PipelineTelemetry Latency(int ms)
    {
        var telemetry = new PipelineTelemetry();
        telemetry.RecordCompose(TimeSpan.FromMilliseconds(1), 1);
        telemetry.RecordPublishedVideo(1 + ms * 10_000L);
        return telemetry;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StreamService_WritesOneCleanReportPerSession(bool secondLaneFails)
    {
        var recorder = new SessionReportRecorder(_reports);
        await using var service = MockHardwareHarness.CreateIdleService(MockHardwareHarness.CreateStubFfmpeg(out var stub));
        try
        {
            service.ReportRecorder = recorder;
            service.EncoderProbe = new FfmpegProbe(new FakeFfmpegProbeRunner(["libx264"]));
            var config = MockHardwareHarness.SyntheticConfig(serverUrl: Url);
            config.StreamKey = Key;
            await service.StartAsync(config);
            Assert.Equal(StreamStatus.Running, service.Status);
            if (secondLaneFails)
            {
                service.Lanes.EnableAlso("Also");
                service.Lanes.Also!.SetStatus(StreamStatus.Reconnecting);
                service.Lanes.Also.SetStatus(StreamStatus.Reconnecting);
                service.Lanes.Also.SetFailed(Key);
                Assert.Equal(StreamStatus.Running, service.Lanes.AggregateStatus);
            }

            await service.StopAsync();
            await service.StopAsync();
            Assert.True(recorder.Flush(TimeSpan.FromSeconds(5)));

            var text = File.ReadAllText(Assert.Single(Directory.GetFiles(_reports.Folder)));
            AssertClean(text);
            using var doc = JsonDocument.Parse(text);
            Assert.Equal(secondLaneFails ? "partial" : "stopped", doc.RootElement.GetProperty("outcome").GetString());
            Assert.Equal(secondLaneFails ? 1 : 0, doc.RootElement.GetProperty("reconnects").GetInt32());
            Assert.NotEqual("unknown", doc.RootElement.GetProperty("encoder").GetString());
        }
        finally
        {
            MockHardwareHarness.DeleteQuietly(stub);
        }
    }
}

[Collection("PulseCastConfigFile")]
public class ReportsLinkTests
{
    [Fact]
    public void Link_LivesInAdvanced_FollowsTheme_AndOpensFolder()
    {
        Exception? fault = null;
        var thread = new Thread(() =>
        {
            try
            {
                using (var form = new MainForm { SuppressFirstRunGuide = true })
                {
                    var panel = form.Controls.Find("settingsAdvancedPanel", true)[0];
                    var link = (LinkLabel)panel.Controls.Find(ReportsLink.ControlName, true)[0];
                    Assert.Contains(link.LinkColor, new[] { AppTheme.Current(false).Accent, AppTheme.Current(true).Accent });
                    Assert.True(link.TabStop);
                }

                using var layout = new TableLayoutPanel();
                var opened = 0;
                ReportsLink.AddTo(layout, () => ++opened > 0);
                var probe = (LinkLabel)layout.Controls[0];
                AppTheme.ApplyToControl(probe, AppTheme.Current(true));
                Assert.Equal(AppTheme.Current(true).Accent, probe.LinkColor);
                typeof(LinkLabel).GetMethod("OnLinkClicked", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(probe, [new LinkLabelLinkClickedEventArgs(probe.Links[0])]);
                Assert.Equal(1, opened);
            }
            catch (Exception ex)
            {
                fault = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "STA reports link test timed out.");
        Assert.Null(fault);
    }
}
