using System.Diagnostics;
using PulseCast.App.Capture;
using PulseCast.App.Models;

namespace PulseCast.App.Services;

public sealed partial class StreamService
{
    /// <summary>How long one of two outputs may block a write. FFmpeg can pause one input for several seconds while probing.</summary>
    internal TimeSpan OutputStallLimit { get; set; } = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Both outputs share the capture pumps, so an encoder that stops reading freezes
    /// the other one too. Ending it frees the pumps, and the exit is reported as a
    /// dropped connection so the usual reconnect rules apply.
    /// </summary>
    private Task<int> WatchForStall(StreamConfig config, Process process, Task<int> exited, bool vertical)
    {
        // A local recording has nothing to reconnect to, and ending it would ruin the file.
        // The vertical recorder has its own watchdog.
        if (config.InputKind != CaptureInputKind.WindowsCapture
            || config.IsRecordOnly
            || _captureBridge is not { PublishesVertical: true } bridge)
        {
            return exited;
        }

        var stalled = 0;
        bridge.WatchLaneWrites(vertical, OutputStallLimit, () =>
        {
            if (_privacyEnding || exited.IsCompleted) return;
            Volatile.Write(ref stalled, 1);
            process.Kill(entireProcessTree: true);
        });

        return exited.ContinueWith(
            t => Volatile.Read(ref stalled) != 0 && t.Result != 0 ? FfmpegExitMessage.Wsaeconnaborted : t.Result,
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }
}
