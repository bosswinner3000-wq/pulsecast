using System.Diagnostics;
using PulseCast.App.Models;

namespace PulseCast.App.Services;

public sealed partial class StreamService
{
    private volatile string[] _recordingPaths = [];

    /// <summary>Files given to the encoders of the latest session, oldest first.</summary>
    public IReadOnlyList<string> RecordingPaths => _recordingPaths;

    private async Task<(Process process, Task<int> exited)> LaunchPublisherAsync(
        StreamConfig config, string resolvedFfmpeg, CancellationToken sessionToken)
        => await LaunchPublisherCoreAsync(WithNewRecordingFile(config), resolvedFfmpeg, sessionToken)
            .ConfigureAwait(false);

    /// <summary>
    /// Every launch, reconnects included, gets a file that does not exist yet. The caller's
    /// config keeps the chosen path, so the saved setting stays the same.
    /// </summary>
    private StreamConfig WithNewRecordingFile(StreamConfig config)
    {
        if (!(config.RecordLocally || config.IsRecordOnly) || string.IsNullOrWhiteSpace(config.LocalRecordingPath))
        {
            return config;
        }

        LocalRecordingPaths.EnsureParentDirectory(config.LocalRecordingPath);
        var launch = CloneConfig(config);
        launch.LocalRecordingPath = LocalRecordingPaths.NewFilePath(config.LocalRecordingPath, DateTime.Now);
        if (!_recordingPaths.Contains(launch.LocalRecordingPath, StringComparer.OrdinalIgnoreCase))
        {
            _recordingPaths = [.. _recordingPaths, launch.LocalRecordingPath];
        }

        return launch;
    }
}
