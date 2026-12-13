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
            Assert.True(telemetry.PercentilePipelineLatencyMs(0.95) > 0);
        }
        finally
        {
            try { File.Delete(path); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void RecordPublishedVideo_PacedStaticRepeats_DoNotInflatePipelineP95()
    {
        var telemetry = new PipelineTelemetry();
        // One compose, then a first publish 5 ms later, then paced repeats of that
        // same frame. Measuring each repeat against the original compose stamp makes
        // pipeline latency grow with hold time (~1 s here) and pushes P95 over 150 ms.
        const long composeStamp = 5_000_000;
        const long firstDelay = 50_000; // 5 ms
        const long period = 400_000; // 40 ms
        telemetry.RecordCompose(TimeSpan.FromMilliseconds(1), composeStamp);
        telemetry.RecordPublishedVideo(composeStamp + firstDelay);
        for (var i = 1; i <= 25; i++)
        {
            telemetry.RecordPublishedVideo(composeStamp + firstDelay + i * period);
        }

        var p95 = telemetry.PercentilePipelineLatencyMs(0.95);
        Assert.True(p95 <= 150, $"pipeline p95 {p95} ms exceeded the 150 ms gate on paced static repeats");
        Assert.True(p95 <= 10, $"pipeline p95 {p95} ms should stay near the 5 ms compose-to-first-publish delay");
        Assert.True(telemetry.EstimatedFpsX100 > 0);

        // A later, genuinely late compose must still be sampled.
        var lateCompose = composeStamp + firstDelay + 25 * period + 5_000_000;
        telemetry.RecordCompose(TimeSpan.FromMilliseconds(1), lateCompose);
        telemetry.RecordPublishedVideo(lateCompose + 2_000_000); // +200 ms
        var p95AfterLate = telemetry.PercentilePipelineLatencyMs(0.95);
        Assert.True(p95AfterLate >= 100, $"late compose was not reflected in pipeline p95 ({p95AfterLate} ms)");
    }

    [Fact]
    public void WriteSessionReport_ReturnsNullAndPreservesPriorFile_WhenNoTelemetrySamples()
    {
        var path = Path.Combine(Path.GetTempPath(), "pulsecast-telemetry-" + Guid.NewGuid().ToString("N") + ".json");
        var missing = Path.Combine(Path.GetTempPath(), "pulsecast-telemetry-missing-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var good = new PipelineTelemetry();
            good.RecordCompose(TimeSpan.FromMilliseconds(4), 100_000);
            good.RecordPublishedVideo(150_000);
            var copies = new CopyAccounting();
            copies.AddPublishedVideo(1);
            var written = good.WriteSessionReport(copies, path);
            Assert.Equal(path, written);
            var before = File.ReadAllText(path);

            var failed = new PipelineTelemetry();
            var dropsOnly = new CopyAccounting();
            dropsOnly.AddDroppedVideo(3);
            var result = failed.WriteSessionReport(dropsOnly, path);

            Assert.Null(result);
            Assert.Null(failed.LastReportPath);
            Assert.Equal(before, File.ReadAllText(path));

            Assert.Null(new PipelineTelemetry().WriteSessionReport(null, missing));
            Assert.False(File.Exists(missing));
        }
        finally
        {
            try { File.Delete(path); } catch { /* ignore */ }
            try { File.Delete(missing); } catch { /* ignore */ }
        }
    }
}
