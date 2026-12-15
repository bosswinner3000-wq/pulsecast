using PulseCast.App.Capture;
using Xunit;

namespace PulseCast.App.Tests;

public class PipelineTelemetryVerticalTests
{
    [Fact]
    public void WriteSessionReport_IncludesVerticalCanvasCounters()
    {
        var telemetry = new PipelineTelemetry();
        telemetry.RecordCompose(TimeSpan.FromMilliseconds(5), 100_000);
        telemetry.RecordPublishedVideo(150_000);
        telemetry.RecordVerticalCanvas(TimeSpan.FromMilliseconds(3));
        telemetry.RecordVerticalCanvas(TimeSpan.FromMilliseconds(7));

        var path = Path.Combine(Path.GetTempPath(), "pulsecast-vcanvas-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var written = telemetry.WriteSessionReport(new CopyAccounting(), path);
            Assert.Equal(path, written);
            var json = File.ReadAllText(path);
            Assert.Contains("\"vertical_canvas_frames\": 2", json, StringComparison.Ordinal);
            Assert.Contains("vertical_canvas_compose_ms_mean", json, StringComparison.Ordinal);
            Assert.Equal(2, telemetry.VerticalCanvasFrames);
            Assert.True(telemetry.MeanVerticalComposeLatencyMs >= 3);
        }
        finally
        {
            try { File.Delete(path); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void Summarize_IncludesVerticalWhenPresent()
    {
        var telemetry = new PipelineTelemetry();
        telemetry.RecordVerticalCanvas(TimeSpan.FromMilliseconds(2));
        var summary = telemetry.Summarize();
        Assert.Contains("vertical_n=1", summary, StringComparison.Ordinal);
    }
}
