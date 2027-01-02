using System.Diagnostics;
using PulseCast.App.Models;

namespace PulseCast.App.Services;

public sealed partial class StreamService
{
    private volatile string[] _recordingPaths = [];

    /// <summary>Files given to the encoders of the latest session, oldest first.</summary>
    public IReadOnlyList<string> RecordingPaths => _recordingPaths;

    private async Task<(Process process, Task<int> exited)> LaunchPublisherAsync(
        StreamConfig config, string resolvedFfmpeg, CancellationToken sessionToken, bool reconnect = false)
        => await LaunchPublisherCoreAsync(WithNewRecordingFile(config, reconnect), resolvedFfmpeg, sessionToken)
            .ConfigureAwait(false);

    /// <summary>
    /// Every launch, reconnects included, gets a file that does not exist yet. The caller's
    /// config keeps the chosen path, so the saved setting stays the same.
    /// </summary>
    private StreamConfig WithNewRecordingFile(StreamConfig config, bool reconnect)
    {
        if (!(config.RecordLocally || config.IsRecordOnly) || string.IsNullOrWhiteSpace(config.LocalRecordingPath))
        {
            return config;
        }

        LocalRecordingPaths.EnsureParentDirectory(config.LocalRecordingPath);
        var launch = CloneConfig(config);
        launch.LocalRecordingPath = LocalRecordingPaths.NewFilePath(config.LocalRecordingPath, DateTime.Now, LastVerticalRecordingPath);
        // Once a continuation is announced, later relaunches such as encoder fallback keep it current.
        if ((reconnect || ContinuedRecordingPath is not null) && _recordingPaths.Any(p =>
                !string.Equals(p, launch.LocalRecordingPath, StringComparison.OrdinalIgnoreCase)
                && VerticalRecording.HasContent(p)))
        {
            ContinuedRecordingPath = launch.LocalRecordingPath;
        }

        // A launch that wrote nothing leaves no part behind.
        _recordingPaths = [.. _recordingPaths.Where(File.Exists), launch.LocalRecordingPath];

        return launch;
    }

    /// <summary>The vertical file must avoid the primary file even before FFmpeg creates it.</summary>
    private StreamConfig WithLaunchedRecording(StreamConfig primary) =>
        _recordingPaths is [.., var launched] ? WithPath(primary, launched) : primary;

    private static StreamConfig WithPath(StreamConfig config, string path)
    {
        var copy = CloneConfig(config);
        copy.LocalRecordingPath = path;
        return copy;
    }
}
