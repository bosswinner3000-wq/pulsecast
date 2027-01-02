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
        Encoder = "Windows",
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
    public void BuildArgumentList_LocalRecording_EncodesOnceViaTee_AndOverwritesWithoutPrompt()
    {
        var config = BaseConfig();
        config.RecordLocally = true;
        config.LocalRecordingPath = @"C:\recordings\session.mp4";

        var args = FfmpegCommandBuilder.BuildArgumentList(config).ToList();

        Assert.Equal("-y", args[0]);
        Assert.DoesNotContain("-nostdin", args);
        Assert.Equal(1, args.Count(a => a == "-c:v"));
        Assert.Equal(1, args.Count(a => a == "h264_mf"));
        Assert.Equal(1, args.Count(a => a == "-b:v"));
        Assert.Equal(1, args.Count(a => a == "-c:a"));

        var teeIndex = args.IndexOf("tee");
        Assert.True(teeIndex > args.IndexOf("-c:v"));
        var spec = args[teeIndex + 1];
        Assert.Contains("[f=flv:onfail=abort]", spec, StringComparison.Ordinal);
        Assert.Contains("rtmp://localhost/live/unit-test-key", spec, StringComparison.Ordinal);
        Assert.Contains("[f=mp4:movflags=+faststart:onfail=abort]", spec, StringComparison.Ordinal);
        Assert.Contains("C:/recordings/session.mp4", spec, StringComparison.Ordinal);
        Assert.DoesNotContain(@"C:\recordings", spec, StringComparison.Ordinal);
        Assert.DoesNotContain(args, a => a.Equals("mp4", StringComparison.Ordinal));
        Assert.DoesNotContain(args, a => a.Equals("flv", StringComparison.Ordinal));
    }

    [Fact]
    public void BuildArgumentList_LocalRecordingRtmps_PutsTlsOnFlvSlaveOnly()
    {
        var config = BaseConfig();
        config.ServerUrl = "rtmps://ingest.example.com/app";
        config.TlsCaFilePath = @"C:\certs\ca.pem";
        config.RecordLocally = true;
        config.LocalRecordingPath = @"C:\Videos\PulseCast\copy.mp4";

        var args = FfmpegCommandBuilder.BuildArgumentList(config).ToList();
        var spec = args[args.IndexOf("tee") + 1];

        Assert.Contains("tls_verify=1", spec, StringComparison.Ordinal);
        Assert.Contains("verifyhost=ingest.example.com", spec, StringComparison.Ordinal);
        Assert.Contains("ca_file=C\\\\:/certs/ca.pem", spec, StringComparison.Ordinal);
        Assert.DoesNotContain("-tls_verify", args);
        var mp4 = spec.Split('|')[1];
        Assert.DoesNotContain("tls_verify", mp4, StringComparison.Ordinal);
        Assert.Contains("C:/Videos/PulseCast/copy.mp4", mp4, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildArgumentList_WithoutRecording_StillUsesYAndSingleFlvOutput()
    {
        var args = FfmpegCommandBuilder.BuildArgumentList(BaseConfig()).ToList();
        Assert.Equal("-y", args[0]);
        Assert.DoesNotContain("tee", args);
        Assert.Equal(1, args.Count(a => a.Equals("flv", StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public void BuildArgumentList_WithoutRecording_HasSingleFlvOutput()
    {
        var args = FfmpegCommandBuilder.BuildArgumentList(BaseConfig());
        Assert.DoesNotContain("mp4", args);
        Assert.DoesNotContain("tee", args);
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
