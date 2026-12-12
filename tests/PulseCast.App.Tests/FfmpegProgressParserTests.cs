using PulseCast.App.Services;
using Xunit;

namespace PulseCast.App.Tests;

public class FfmpegProgressParserTests
{
    [Fact]
    public void IngestLine_CompletesSnapshot_OnProgressContinue()
    {
        var parser = new FfmpegProgressParser();
        Assert.Null(parser.IngestLine("frame=120"));
        Assert.Null(parser.IngestLine("fps=30.0"));
        Assert.Null(parser.IngestLine("out_time_us=4000000"));
        Assert.Null(parser.IngestLine("bitrate=2500.0kbits/s"));
        Assert.Null(parser.IngestLine("total_size=N/A"));
        Assert.Null(parser.IngestLine("speed=1.0x"));

        var snapshot = parser.IngestLine("progress=continue");
        Assert.NotNull(snapshot);
        Assert.Equal("continue", snapshot!.Progress);
        Assert.Equal(120, snapshot.Frame);
        Assert.Equal(30.0, snapshot.Fps);
        Assert.Equal(4_000_000, snapshot.OutTimeUs);
        Assert.Equal(2500.0, snapshot.BitrateKbps);
        Assert.Null(snapshot.TotalSize); // N/A
        Assert.Equal("1.0x", snapshot.Speed);
        Assert.Same(snapshot, parser.LastSnapshot);
    }

    [Fact]
    public void IngestLine_IgnoresMalformedAndTruncated()
    {
        var parser = new FfmpegProgressParser();
        Assert.Null(parser.IngestLine(""));
        Assert.Null(parser.IngestLine("   "));
        Assert.Null(parser.IngestLine("noequals"));
        Assert.Null(parser.IngestLine("=novaluekey"));
        Assert.Null(parser.IngestLine("key="));
        Assert.Null(parser.IngestLine("frame=10"));
        var snapshot = parser.IngestLine("progress=end");
        Assert.NotNull(snapshot);
        Assert.Equal(10, snapshot!.Frame);
        Assert.Equal("end", snapshot.Progress);
    }

    [Fact]
    public void IngestChunk_HandlesSplitLinesAcrossChunks()
    {
        var parser = new FfmpegProgressParser();
        var remainder = string.Empty;

        Assert.Empty(parser.IngestChunk(ref remainder, "frame=5\nfps=2"));
        Assert.Equal("fps=2", remainder);

        var completed = parser.IngestChunk(ref remainder, "9.5\nout_time_ms=1000\nprogress=continue\n");
        Assert.Single(completed);
        Assert.Equal(5, completed[0].Frame);
        Assert.Equal(29.5, completed[0].Fps);
        Assert.Equal(1_000_000, completed[0].OutTimeUs);
        Assert.Equal(string.Empty, remainder);
    }

    [Fact]
    public void IngestChunk_HandlesCrLfAndMultipleBlocks()
    {
        var parser = new FfmpegProgressParser();
        var remainder = string.Empty;
        var chunk = "frame=1\r\nprogress=continue\r\nframe=2\r\nprogress=end\r\n";
        var completed = parser.IngestChunk(ref remainder, chunk);
        Assert.Equal(2, completed.Count);
        Assert.Equal(1, completed[0].Frame);
        Assert.Equal(2, completed[1].Frame);
        Assert.Equal("end", completed[1].Progress);
    }
}
