namespace PulseCast.App.Services;

/// <summary>What the remote page is told about the session. Fixed wording only, so addresses and keys stay on the PC.</summary>
internal sealed partial class SessionCommandController
{
    private string? _replayError;

    /// <summary>Optional name of the destination chosen on the PC.</summary>
    public Func<string?>? Destination { get; init; }

    private RemoteSessionStatus DescribeForRemote(RemoteSessionStatus status)
    {
        var destination = Destination?.Invoke();
        var also = status.AlsoSendToPlain;
        var recordOnly = VerticalRecording.RecordsOnly(destination, also);
        // With a recording as the main output, the live service is the second one.
        var live = OutputDestination.IsRecordOnly(destination) ? also : destination;
        var lanes = _service.Lanes;
        return status with
        {
            StreamStatusPlain = recordOnly
                ? status.StreamStatusPlain switch
                {
                    "Streaming" => "Recording",
                    "Not streaming" => "Not recording",
                    var other => other
                }
                : status.StreamStatusPlain,
            RecordOnly = recordOnly,
            ServiceName = live is OutputDestination.Twitch or OutputDestination.YouTube ? live : null,
            AlsoSendToPlain = also is null || OutputDestination.All.Contains(also) ? also : "another destination",
            LoadWarningPlain = status.LoadWarningPlain is { } warning ? RemoteWarning(warning) : null,
            Outputs = status.IsStreaming && lanes.Also is { } second
                ? [new RemoteOutput("main", lanes.Primary.Status.ToString()), new RemoteOutput("second", second.Status.ToString())]
                : null
        };
    }

    private static string RemoteWarning(string warning) => warning
        .Replace("Frames are being dropped under load.", "Your video is getting choppy.")
        .Replace("Encoder looks overloaded — output is falling behind.", "Your PC is having trouble keeping up with the video.")
        .Replace(" Next: Lower video quality.", " You can lower the video quality on your PC.");

    private string? TakeFromRemote()
    {
        if (TryTake()) return null;
        if (!_view.StudioModeOn) return "Studio mode is off. Turn it on in Advanced on the PC.";
        return _service.Studio.IsPrivacyCoverVisible || _service.Preview.IsPrivacyCoverVisible
            ? "Everything is hidden, so nothing can be shown."
            : "Nothing is up next. Choose a layout first.";
    }

    private string ReplayFailure()
    {
        if (!_service.Replay.IsEnabled) return "Replay is off. Turn it on in Advanced on the PC.";
        if (_replayError?.StartsWith("Replay buffer is empty", StringComparison.Ordinal) != true)
        {
            return "Could not save the replay. Check the PC for details.";
        }

        return _service.Preview.IsPrivacyCoverVisible ? "There is no replay to save while everything is hidden."
            : _session.IsActive ? "There is no replay to save yet."
            : "Start streaming or recording to save a replay.";
    }
}
