using System.Diagnostics;
using PulseCast.App.Capture;
using PulseCast.App.Models;

namespace PulseCast.App.Services;

public sealed partial class StreamService
{
    private const string TeeCopy = "|[f=mp4:movflags=+faststart:onfail=abort]";
    private const string FragmentedTeeCopy = "|[f=mp4:movflags=+frag_keyframe+delay_moov+default_base_moof:flush_packets=1:onfail=abort]";

    /// <summary>How long one of two outputs may block a write. FFmpeg can pause one input for several seconds while probing.</summary>
    internal TimeSpan OutputStallLimit { get; set; } = TimeSpan.FromSeconds(15);

    // A local recording has nothing to reconnect to, and ending it would ruin the file.
    // The vertical recorder has its own watchdog.
    private bool IsWatched(StreamConfig config) =>
        config.InputKind == CaptureInputKind.WindowsCapture
        && !config.IsRecordOnly
        && _captureBridge is { PublishesVertical: true };

    /// <summary>
    /// A stalled FFmpeg ignores a request to quit, and its network timeout can fire after
    /// the watchdog. Writing the local copy in fragments keeps it playable after a kill.
    /// flush_packets puts each fragment on disk even when the picture barely changes.
    /// </summary>
    private string KeepCopyPlayable(StreamConfig config, string text)
    {
        if (!config.RecordLocally || !IsWatched(config)) return text;
        var at = text.LastIndexOf(TeeCopy, StringComparison.Ordinal);
        return at < 0 ? text : string.Concat(text.AsSpan(0, at), FragmentedTeeCopy, text.AsSpan(at + TeeCopy.Length));
    }

    private IReadOnlyList<string> KeepCopyPlayable(StreamConfig config, IReadOnlyList<string> args)
    {
        var last = KeepCopyPlayable(config, args[^1]);
        if (ReferenceEquals(last, args[^1])) return args;
        var copy = args.ToArray();
        copy[^1] = last;
        return copy;
    }

    /// <summary>
    /// Both outputs share the capture pumps, so an encoder that stops reading freezes
    /// the other one too. Ending it frees the pumps, and the exit is reported as a
    /// dropped connection so the usual reconnect rules apply.
    /// </summary>
    private Task<int> WatchForStall(StreamConfig config, Process process, Task<int> exited, bool vertical)
    {
        if (!IsWatched(config) || _captureBridge is not { } bridge)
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
