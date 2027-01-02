using System.Diagnostics;
using System.Text.Json;
using PulseCast.App.Capture;
using PulseCast.App.Services;
using PulseCast.App.Tests.Fakes;
using Xunit;

namespace PulseCast.App.Tests;

public class VerticalSpeedAndHealthTests
{
    [Theory]
    [InlineData(0f, 0f, 0f, 0f)]
    [InlineData(0.2f, 0.1f, 0.1f, 0.3f)]
    [InlineData(0.6f, 0f, 0.3f, 0f)]
    public void Compose_MatchesReferenceCropAndScale_InReusedBuffer(float l, float t, float r, float b)
    {
        const int w = 96, h = 54;
        var source = Noise(w, h);
        var canvas = new VerticalCanvas(36, 64) { Enabled = true };
        canvas.SetCrop(l, t, r, b);
        var reuse = new byte[36 * 64 * 4];
        Array.Fill(reuse, (byte)77);

        var result = VerticalCanvasCompositor.Compose(source, w, h, new PreviewLayerGraph(), canvas, null, false, reuse);

        Assert.Same(reuse, result);
        int left = (int)Math.Floor(l * w), top = (int)Math.Floor(t * h);
        var cw = BgraScaler.EvenFloor(w - left - (int)Math.Floor(r * w));
        var ch = BgraScaler.EvenFloor(h - top - (int)Math.Floor(b * h));
        var scale = Math.Max(36 / (double)cw, 64 / (double)ch);
        var fw = Math.Min(cw, (int)Math.Round(36 / scale));
        var fh = Math.Min(ch, (int)Math.Round(64 / scale));
        Assert.Equal(Reference(source, w, left + (cw - fw) / 2, top + (ch - fh) / 2, fw, fh, 36, 64), result);
    }

    [Fact]
    public void FitScale_MatchesReference()
    {
        var source = Noise(31, 17);
        Assert.Equal(Reference(source, 31, 0, 0, 31, 17, 50, 40), BgraScaler.FitScale(source, 31, 17, 50, 40));
        Assert.Equal(Reference(source, 31, 0, 0, 31, 17, 12, 9), BgraScaler.FitScale(source, 31, 17, 12, 9));
    }

    [Fact]
    public void TextLayer_ReusesGlyphs_AndRedrawsWhenTextChanges()
    {
        var graph = new PreviewLayerGraph();
        var text = graph.AddFromCatalog(PreviewLayerKind.Text);
        graph.SetText(text.Id, "One");
        var canvas = new VerticalCanvas(180, 320) { Enabled = true };
        var source = Noise(320, 180);

        var first = VerticalCanvasCompositor.Compose(source, 320, 180, graph, canvas);
        Assert.Equal(first, VerticalCanvasCompositor.Compose(source, 320, 180, graph, canvas));
        graph.SetText(text.Id, "Two");
        Assert.NotEqual(first, VerticalCanvasCompositor.Compose(source, 320, 180, graph, canvas));
    }

    [Fact]
    public void TranslucentSolid_MatchesPerPixelBlend()
    {
        var graph = new PreviewLayerGraph();
        var layer = graph.AddFromCatalog(PreviewLayerKind.CameraStub);
        (layer.StubB, layer.StubG, layer.StubR) = (10, 128, 250);
        graph.SetOpacity(layer.Id, 0.6f);
        var canvas = new VerticalCanvas(18, 32) { Enabled = true };
        canvas.SetPlacement(layer.Id, new VerticalLayerPlacement { Width = 1, Height = 1 });
        var source = Noise(18, 32);
        var expected = (byte[])source.Clone();
        for (var i = 0; i < expected.Length; i += 4)
        {
            expected[i] = (byte)(expected[i] + (int)((10 - expected[i]) * 0.6f));
            expected[i + 1] = (byte)(expected[i + 1] + (int)((128 - expected[i + 1]) * 0.6f));
            expected[i + 2] = (byte)(expected[i + 2] + (int)((250 - expected[i + 2]) * 0.6f));
            expected[i + 3] = 255;
        }

        Assert.Equal(expected, VerticalCanvasCompositor.Compose(source, 18, 32, graph, canvas));
    }

    [Fact]
    public void VerticalLoad_AccumulatesAcrossReconnects_AndReachesReports()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pulsecast-vload-" + Guid.NewGuid().ToString("N"));
        try
        {
            var load = new VerticalEncoderLoad();
            var telemetry = new PipelineTelemetry { VerticalEncoder = load };
            Assert.Null(telemetry.VerticalEncoderStats);
            load.EncoderStarted();
            load.Observe(MockHardwareHarness.Snap(30, "1.0x", 5) with { Frame = 60, BitrateKbps = 2500 });
            load.EncoderStarted();
            load.Observe(MockHardwareHarness.Snap(20, "0.5x", 8) with { Frame = 60 });

            var stats = telemetry.VerticalEncoderStats!;
            Assert.Equal(120, stats.Frames);
            Assert.Equal(24, stats.AverageFps!.Value, 3);
            Assert.Equal(13, stats.DroppedFrames);
            Assert.Equal(0.5, stats.Speed);
            Assert.Contains("vertical_enc_frames=120", telemetry.Summarize());

            telemetry.RecordCompose(TimeSpan.FromMilliseconds(1), 1);
            using (var doc = JsonDocument.Parse(File.ReadAllText(telemetry.WriteSessionReport(null, Path.Combine(dir, "t.json"))!)))
            {
                Assert.Equal(13, doc.RootElement.GetProperty("vertical_encoder").GetProperty("dropped_frames").GetInt64());
            }

            var reports = new LocalReports(Path.Combine(dir, "reports"));
            var recorder = new SessionReportRecorder(reports);
            recorder.Begin();
            recorder.UseVerticalLoad(load);
            recorder.OnStatus(StreamStatus.Running, "h264_mf", false);
            recorder.OnStatus(StreamStatus.Stopped, "h264_mf", false);
            Assert.True(recorder.Flush(TimeSpan.FromSeconds(5)));
            using var report = JsonDocument.Parse(File.ReadAllText(Assert.Single(Directory.GetFiles(reports.Folder))));
            Assert.Equal(24, report.RootElement.GetProperty("verticalEncoder").GetProperty("averageFps").GetDouble());
        }
        finally
        {
            MockHardwareHarness.DeleteQuietly(dir);
        }
    }

    [Fact(Timeout = 25000)]
    public async Task VerticalDrain_RaisesWarning_AndRecordsLoad()
    {
        var stub = MockHardwareHarness.CreateStubFfmpeg(out var dir);
        var samples = StreamHealthMonitor.DefaultWarmupSamples + 10;
        var emit = string.Concat(Enumerable.Repeat("echo fps=5.0&echo speed=0.30x&echo drop_frames=0&echo progress=continue&", samples));
        var launch = 0;
        var service = new StreamService(info =>
        {
            if (Interlocked.Increment(ref launch) == 1) return MockHardwareHarness.CreateIdleProcess();
            info.ArgumentList.Clear();
            info.FileName = "cmd.exe";
            info.Arguments = "/c " + emit + "ping 127.0.0.1 -n 30 > nul";
            return new Process { StartInfo = info, EnableRaisingEvents = true };
        })
        {
            FfmpegPath = stub,
            GracefulQuitDeadline = TimeSpan.FromMilliseconds(200),
            ForcedExitDeadline = TimeSpan.FromSeconds(3),
            DrainDeadline = TimeSpan.FromSeconds(2)
        };
        try
        {
            var raised = new TaskCompletionSource<StreamHealthWarning>(TaskCreationOptions.RunContinuationsAsynchronously);
            service.HealthChanged += w => { if (w is not null) raised.TrySetResult(w); };
            var config = MockHardwareHarness.SyntheticConfig(EncoderLabels.Windows, "h264_mf");
            config.AlsoSendTo = OutputDestination.CustomSrt;
            config.AlsoServerUrl = "srt://127.0.0.1:9000";
            config.AlsoStreamKey = "second-test-key";
            await service.StartAsync(config);
            Assert.Equal(StreamStatus.Running, service.Status);

            var warning = await raised.Task.WaitAsync(TimeSpan.FromSeconds(15));
            Assert.Equal(StreamService.VerticalOverloadStatus, warning.PlainStatus);
            Assert.Null(service.HealthMonitor.ActiveWarning);
            Assert.Equal(warning, service.ActiveHealthWarning);
            Assert.NotNull(service.LastVerticalProgress);
            Assert.Equal(0.3, service.VerticalEncoderLoad!.Speed);

            // A main-encoder reconnect must not hide the vertical warning.
            service.ResetHealthAfterReconnect();
            Assert.Equal(warning, service.LastHealthWarning);

            await service.StopAsync();
            Assert.Null(service.LastHealthWarning);
            Assert.StartsWith("Session health:", service.LastPostStreamSummary);
            Assert.Contains(StreamService.VerticalOverloadStatus, service.LastPostStreamSummary);
        }
        finally
        {
            await MockHardwareHarness.DisposeQuietly(service, dir: dir);
        }
    }
    private static byte[] Noise(int w, int h)
    {
        var bytes = new byte[w * h * 4];
        new Random(7).NextBytes(bytes);
        return bytes;
    }

    private static byte[] Reference(byte[] src, int stride, int left, int top, int w, int h, int dw, int dh)
    {
        var dst = new byte[dw * dh * 4];
        for (var y = 0; y < dh; y++)
        for (var x = 0; x < dw; x++)
        {
            var si = ((top + y * h / dh) * stride + left + x * w / dw) * 4;
            Array.Copy(src, si, dst, (y * dw + x) * 4, 4);
        }

        return dst;
    }
}
