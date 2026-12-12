using PulseCast.App.Capture;
using Xunit;

namespace PulseCast.App.Tests;

public class PipelineTelemetryTests
{
    [Fact]
    public void RecordPublishedVideo_UsesMonotonicClock_EvenFromZero()
    {
        var telemetry = new PipelineTelemetry();
        telemetry.RecordPublishedVideo(0); // must initialize (old bug: treated 0 as "not started")
        telemetry.RecordPublishedVideo(5_000_000);
        telemetry.RecordPublishedVideo(10_000_000);

        Assert.True(telemetry.EstimatedFpsX100 > 0);
    }

    [Fact]
    public void WriteSessionReport_IncludesP95AndDropCounters()
    {
        var telemetry = new PipelineTelemetry();
        for (var i = 0; i < 20; i++)
        {
            telemetry.RecordCompose(TimeSpan.FromMilliseconds(10 + i), (i + 1) * 100_000);
            telemetry.RecordPublishedVideo((i + 1) * 1_000_000);
        }

        var copies = new CopyAccounting();
        copies.AddPublishedVideo(100);
        copies.AddDroppedVideo(1);
        copies.AddPublishedAudio(200);
        copies.AddDroppedAudio(0);

        var path = Path.Combine(Path.GetTempPath(), "pulsecast-telemetry-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var written = telemetry.WriteSessionReport(copies, path);
            Assert.Equal(path, written);
            Assert.True(File.Exists(path));
            var json = File.ReadAllText(path);
            Assert.Contains("compose_ms_p95", json, StringComparison.Ordinal);
            Assert.Contains("pipeline_ms_p95", json, StringComparison.Ordinal);
            Assert.Contains("\"v_pub\": 100", json, StringComparison.Ordinal);
            Assert.Contains("\"v_drop\": 1", json, StringComparison.Ordinal);
            Assert.Contains("\"a_pub\": 200", json, StringComparison.Ordinal);
            Assert.True(telemetry.PercentileComposeLatencyMs(0.95) >= 10);
        }
        finally
        {
            try { File.Delete(path); } catch { /* ignore */ }
        }
    }
}
