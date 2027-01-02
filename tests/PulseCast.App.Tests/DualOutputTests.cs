using PulseCast.App.Capture;
using PulseCast.App.Models;
using PulseCast.App.Services;
using PulseCast.App.Validation;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Milestone 5.2: Also send to + landscape/vertical dual output with independent lanes.</summary>
public class DualOutputTests
{
    [Fact]
    public void AlsoSendTo_IsNotAProtocolClass_AndListsOffFirst()
    {
        Assert.Equal("Also send to", DualOutput.AlsoSendToLabel);
        Assert.Equal("Off", DualOutput.Off);
        Assert.Equal(DualOutput.Off, DualOutput.AlsoSendToChoices[0]);
        Assert.DoesNotContain(DualOutput.AlsoSendToChoices, c => c.Contains("Dual", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(DualOutput.AlsoSendToChoices, c => c.Equals("Protocol", StringComparison.OrdinalIgnoreCase));
        // Same destination catalog as primary — not a new protocol family.
        foreach (var dest in OutputDestination.All)
        {
            Assert.Contains(dest, DualOutput.AlsoSendToChoices);
        }
    }

    [Fact]
    public void Routing_MapsLandscapeToPrimary_AndVerticalToAlso()
    {
        Assert.Equal(OutputCanvas.Landscape, DualOutput.CanvasForLane(DestinationLaneId.Primary));
        Assert.Equal(OutputCanvas.Vertical, DualOutput.CanvasForLane(DestinationLaneId.AlsoSendTo));
        Assert.False(DualOutput.IsEnabled(DualOutput.Off));
        Assert.False(DualOutput.IsEnabled(null));
        Assert.True(DualOutput.IsEnabled(OutputDestination.YouTube));
    }

    [Fact]
    public void DestinationLaneSet_PrimaryChange_RaisesSetChanged()
    {
        var lanes = new DestinationLaneSet();
        var raised = 0;
        lanes.Changed += () => Interlocked.Increment(ref raised);

        lanes.Primary.SetStatus(StreamStatus.Running);

        Assert.True(raised >= 1);
        Assert.Equal(StreamStatus.Running, lanes.Primary.Status);

        lanes.Dispose();
        var afterDispose = raised;
        lanes.Primary.SetStatus(StreamStatus.Stopped);
        Assert.Equal(afterDispose, raised);
    }

    [Fact]
    public void DestinationLaneSet_OneFail_DoesNotKillTheOther()
    {
        var lanes = new DestinationLaneSet();
        lanes.EnableAlso(OutputDestination.YouTube);
        lanes.Primary.SetStatus(StreamStatus.Running);
        lanes.Also!.SetStatus(StreamStatus.Running);

        lanes.Primary.SetFailed("Primary RTMP aborted.");

        Assert.Equal(StreamStatus.Failed, lanes.Primary.Status);
        Assert.Equal(StreamStatus.Running, lanes.Also.Status);
        Assert.True(lanes.AnyRunning);
        Assert.Equal(StreamStatus.Running, lanes.AggregateStatus);
        Assert.Contains("Primary", lanes.Primary.LastFailure, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void DestinationLaneSet_AlsoReconnect_LeavesPrimaryRunning()
    {
        var lanes = new DestinationLaneSet();
        lanes.EnableAlso(OutputDestination.Twitch);
        lanes.Primary.SetStatus(StreamStatus.Running);
        lanes.Also!.SetStatus(StreamStatus.Running);

        lanes.Also.SetStatus(StreamStatus.Reconnecting);

        Assert.Equal(StreamStatus.Running, lanes.Primary.Status);
        Assert.Equal(StreamStatus.Reconnecting, lanes.Also.Status);
        Assert.True(lanes.AnyRunning);
        Assert.Equal(StreamStatus.Running, lanes.AggregateStatus);
    }

    [Fact]
    public void StreamConfig_AlsoSendTo_RoundTripsPreferences_WithoutAlsoKey()
    {
        var config = new StreamConfig
        {
            Destination = OutputDestination.LocalTest,
            ServerUrl = "rtmp://localhost/live",
            StreamKey = "primary-key",
            AlsoSendTo = OutputDestination.YouTube,
            AlsoServerUrl = "rtmps://a.rtmps.youtube.com/live2",
            AlsoStreamKey = "also-secret"
        };

        var prefs = config.ToPreferences();
        Assert.Equal(OutputDestination.YouTube, prefs.AlsoSendTo);
        Assert.Equal("rtmps://a.rtmps.youtube.com/live2", prefs.AlsoServerUrl);
        // Keys stay ephemeral — preferences must not grow an AlsoStreamKey.
        Assert.Null(prefs.GetType().GetProperty("AlsoStreamKey"));

        var restored = StreamConfig.FromPreferences(prefs);
        Assert.Equal(OutputDestination.YouTube, restored.AlsoSendTo);
        Assert.Equal("rtmps://a.rtmps.youtube.com/live2", restored.AlsoServerUrl);
        Assert.Equal(string.Empty, restored.AlsoStreamKey);
        Assert.Equal(string.Empty, restored.StreamKey);
    }

    [Fact]
    public void Validator_RejectsAlsoSendToWhenIncomplete_AndAcceptsWhenOff()
    {
        var off = new StreamConfig
        {
            ServerUrl = "rtmp://localhost/live",
            StreamKey = "k",
            Destination = OutputDestination.LocalTest,
            AlsoSendTo = DualOutput.Off
        };
        Assert.True(StreamConfigValidator.TryValidate(off, out _));

        var bad = new StreamConfig
        {
            ServerUrl = "rtmp://localhost/live",
            StreamKey = "k",
            Destination = OutputDestination.LocalTest,
            AlsoSendTo = OutputDestination.Twitch,
            AlsoServerUrl = string.Empty,
            AlsoStreamKey = string.Empty
        };
        Assert.False(StreamConfigValidator.TryValidate(bad, out var error));
        Assert.Contains("Also send to", error, StringComparison.OrdinalIgnoreCase);

        var good = new StreamConfig
        {
            ServerUrl = "rtmp://localhost/live",
            StreamKey = "k",
            Destination = OutputDestination.LocalTest,
            AlsoSendTo = OutputDestination.Twitch,
            AlsoServerUrl = "rtmps://ingest.global-contribute.live-video.net/app",
            AlsoStreamKey = "also-key"
        };
        Assert.True(StreamConfigValidator.TryValidate(good, out _));
    }

    [Fact]
    public void BuildAlsoLaneConfig_UsesVerticalCanvas_AndSeparateDestination()
    {
        var primary = new StreamConfig
        {
            ServerUrl = "rtmp://localhost/live",
            StreamKey = "primary",
            Destination = OutputDestination.LocalTest,
            AlsoSendTo = OutputDestination.YouTube,
            AlsoServerUrl = "rtmps://a.rtmps.youtube.com/live2",
            AlsoStreamKey = "also",
            Encoder = "Windows",
            BitrateKbps = 2500,
            RecordLocally = true,
            LocalRecordingPath = @"C:\Videos\PulseCast\copy.mp4"
        };
        var vertical = new VerticalCanvas();
        var also = DualOutput.BuildAlsoLaneConfig(primary, vertical);

        Assert.Equal(OutputDestination.YouTube, also.Destination);
        Assert.Equal("rtmps://a.rtmps.youtube.com/live2", also.ServerUrl);
        Assert.Equal("also", also.StreamKey);
        Assert.Equal(OutputCanvas.Vertical, also.PublishCanvas);
        Assert.Equal(vertical.Width, also.CaptureWidth);
        Assert.Equal(vertical.Height, also.CaptureHeight);
        // Save a copy stays on the landscape/primary lane.
        Assert.False(also.RecordLocally);
        Assert.Equal(DualOutput.Off, also.AlsoSendTo);
    }

    [Fact]
    public void Ffmpeg_VerticalSynthetic_UsesPortraitTestsrcSize()
    {
        var config = new StreamConfig
        {
            ServerUrl = "rtmp://localhost/live/vertical",
            StreamKey = "v-key",
            Destination = OutputDestination.LocalTest,
            Encoder = "Windows",
            BitrateKbps = 2500,
            PublishCanvas = OutputCanvas.Vertical,
            CaptureWidth = 1080,
            CaptureHeight = 1920
        };

        var args = FfmpegCommandBuilder.BuildArgumentList(config).ToList();
        Assert.Contains(args, a => a.Contains("1080x1920", StringComparison.Ordinal));
        Assert.DoesNotContain(args, a => a.Contains("1280x720", StringComparison.Ordinal));
    }

    [Fact]
    public void Honesty_DocumentsReceiverProofDeferredToDev()
    {
        Assert.Contains("receiver", DualOutput.ReceiverProofHonesty, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("pending", DualOutput.ReceiverProofHonesty, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("PulseCast Dev", DualOutput.ReceiverProofHonesty, StringComparison.Ordinal);
        Assert.DoesNotContain("PulseCast Dev", VerticalCanvas.DualDestinationHonesty, StringComparison.Ordinal);
        Assert.DoesNotContain("waits on Milestone 5.2", VerticalCanvas.DualDestinationHonesty, StringComparison.Ordinal);
        Assert.Contains("Also send to", VerticalCanvas.DualDestinationHonesty, StringComparison.OrdinalIgnoreCase);
    }
}
