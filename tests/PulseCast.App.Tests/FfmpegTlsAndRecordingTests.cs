using PulseCast.App.Models;
using PulseCast.App.Services;
using Xunit;

namespace PulseCast.App.Tests;

public class FfmpegTlsAndRecordingTests
{
    private static StreamConfig BaseConfig() => new()
    {
        ServerUrl = "rtmp://localhost/live",
        StreamKey = "unit-test-key",
        Encoder = "x264",
        BitrateKbps = 2500
    };

    [Fact]
    public void BuildArgumentList_Rtmps_AddsTlsVerifyFlags()
    {
        var config = BaseConfig();
        config.ServerUrl = "rtmps://ingest.example.com:443/app";

        var args = FfmpegCommandBuilder.BuildArgumentList(config);

        Assert.Contains("-tls_verify", args);
        var verifyIndex = args.ToList().IndexOf("-tls_verify");
        Assert.True(verifyIndex >= 0);
        Assert.Equal("1", args[verifyIndex + 1]);
        Assert.Contains("-verifyhost", args);
        var hostIndex = args.ToList().IndexOf("-verifyhost");
        Assert.Equal("ingest.example.com", args[hostIndex + 1]);
    }

    [Fact]
    public void BuildArgumentList_Rtmps_AddsCaFileWhenConfigured()
    {
        var config = BaseConfig();
        config.ServerUrl = "rtmps://ingest.example.com/app";
        config.TlsCaFilePath = @"C:\certs\ca.pem";

        var args = FfmpegCommandBuilder.BuildArgumentList(config);

        Assert.Contains("-ca_file", args);
        var caIndex = args.ToList().IndexOf("-ca_file");
        Assert.Equal(@"C:\certs\ca.pem", args[caIndex + 1]);
    }

    [Fact]
    public void BuildArgumentList_Rtmp_DoesNotAddTlsFlags()
    {
        var args = FfmpegCommandBuilder.BuildArgumentList(BaseConfig());

        Assert.DoesNotContain("-tls_verify", args);
        Assert.DoesNotContain("-ca_file", args);
        Assert.DoesNotContain("-verifyhost", args);
    }

    [Fact]
    public void BuildArgumentList_Rtmps_CanDisableTlsVerify()
    {
        var config = BaseConfig();
        config.ServerUrl = "rtmps://ingest.example.com/app";
        config.TlsVerify = false;

        var args = FfmpegCommandBuilder.BuildArgumentList(config);

        Assert.DoesNotContain("-tls_verify", args);
        Assert.DoesNotContain("-verifyhost", args);
    }

    [Fact]
    public void BuildArgumentList_LocalRecording_AddsSecondMp4Output()
    {
        var config = BaseConfig();
        config.RecordLocally = true;
        config.LocalRecordingPath = @"C:\recordings\session.mp4";

        var args = FfmpegCommandBuilder.BuildArgumentList(config);

        Assert.Contains("-f", args);
        Assert.Contains("flv", args);
        Assert.Contains("mp4", args);
        Assert.Contains(@"C:\recordings\session.mp4", args);

        var flvIndex = args.ToList().LastIndexOf("flv");
        var mp4Index = args.ToList().IndexOf("mp4");
        Assert.True(mp4Index > flvIndex, "mp4 output should follow the RTMP flv output.");
    }

    [Fact]
    public void BuildArgumentList_WithoutRecording_HasSingleFlvOutput()
    {
        var args = FfmpegCommandBuilder.BuildArgumentList(BaseConfig());
        Assert.DoesNotContain("mp4", args);
        Assert.Equal(1, args.Count(a => a.Equals("flv", StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public void BuildDiagnosticSummary_RedactsStreamKey_WithRecordingAndTls()
    {
        var config = BaseConfig();
        config.ServerUrl = "rtmps://ingest.example.com/app";
        config.StreamKey = "super-secret-key";
        config.TlsCaFilePath = @"C:\certs\ca.pem";
        config.RecordLocally = true;
        config.LocalRecordingPath = @"C:\recordings\session.mp4";

        var summary = FfmpegCommandBuilder.BuildDiagnosticSummary(config);

        Assert.DoesNotContain("super-secret-key", summary, StringComparison.Ordinal);
        Assert.Contains("tls_verify", summary, StringComparison.OrdinalIgnoreCase);
    }
}
