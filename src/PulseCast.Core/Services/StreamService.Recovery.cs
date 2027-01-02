using PulseCast.App.Capture;
using PulseCast.App.Models;

namespace PulseCast.App.Services;

public sealed partial class StreamService
{
    private volatile bool _primaryDelivered;
    private volatile bool _alsoDelivered;

    /// <summary>Test seam for the wait before each republish attempt.</summary>
    internal Func<TimeSpan, CancellationToken, Task> RepublishDelay { get; set; } = Task.Delay;

    internal TimeSpan RepublishStableAfter { get; set; } = RepublishRetry.StableAfter;

    private Task WaitBeforeRepublishAsync(int attempt, CancellationToken token)
    {
        var delay = RepublishRetry.DelayBefore(attempt, RepublishBackoff);
        return delay > TimeSpan.Zero ? RepublishDelay(delay, token) : Task.CompletedTask;
    }

    /// <summary>
    /// A server that never accepted this lane fails at once, so a wrong address is
    /// reported promptly. Once the lane has streamed or is recovering, it is retried.
    /// </summary>
    private bool IsRetryableExit(int exitCode, int retries, bool delivered)
    {
        if (TransientDisconnectOverride is { } custom)
        {
            return custom(exitCode);
        }

        return FfmpegExitMessage.IsTransientRtmpDisconnect(exitCode)
               && (exitCode != FfmpegExitMessage.ConnectTimedOut || retries > 0 || delivered);
    }

    private int RetriesUsed(int retries, bool delivered, TimeSpan uptime)
        => delivered && uptime >= RepublishStableAfter ? 0 : retries;

    private string? _firstRecordingPath;

    /// <summary>The new file a reconnect continued Save a copy in, or null when there is none.</summary>
    public string? ContinuedRecordingPath { get; private set; }

    /// <summary>FFmpeg overwrites its output, so a relaunch records beside what was already saved.</summary>
    private void KeepEarlierRecording(StreamConfig config)
    {
        if (!config.RecordLocally || config.LocalRecordingPath is not { Length: > 0 } current
            || !VerticalRecording.HasContent(current))
        {
            return;
        }

        var first = _firstRecordingPath ??= current;
        var stem = Path.Combine(Path.GetDirectoryName(first) ?? string.Empty, Path.GetFileNameWithoutExtension(first));
        var extension = Path.GetExtension(first);
        var next = current;
        for (var part = 2; File.Exists(next); part++)
        {
            next = $"{stem}-{part}{extension}";
        }

        config.LocalRecordingPath = ContinuedRecordingPath = next;
    }

    private bool FallbackEncoderAvailable =>
        LastEncoderSelection?.Capabilities
            .FirstOrDefault(c => string.Equals(c.Label, EncoderLabels.Windows, StringComparison.OrdinalIgnoreCase))
            ?.Available
        ?? true; // pre-resolved path: assume soft encode is the documented target

    // The encoder each process started with. The other lane may fall back first.
    private string? _primaryLaunchedEncoder;
    private string? _alsoLaunchedEncoder;

    private bool ShouldFallBackAfterExit(StreamConfig? config, string? launched, int exitCode, string stderr)
    {
        var id = launched ?? string.Empty;
        return config is not null
               && AllowEncoderFallback
               && !_privacyEnding
               && _resolvedFfmpegPath is not null
               && FfmpegProbe.IsHardwareEncoderId(id)
               && !FfmpegExitMessage.IsTransientRtmpDisconnect(exitCode)
               && FfmpegExitMessage.IsVideoEncoderOpenFailure(stderr, id)
               && FallbackEncoderAvailable
               && (config.InputKind != CaptureInputKind.WindowsCapture || _captureSession is not null);
    }

    private void FallBackAfterExit(StreamConfig config, string prior, int exitCode)
    {
        UseFallbackEncoder(config, prior, $"Hardware encode failed at launch ({prior}): code {exitCode}.");
        // Later relaunches of either lane use the encoder that works.
        foreach (var lane in new[] { _activeConfig, _alsoConfig })
        {
            if (lane is null) continue;
            lane.ResolvedFfmpegEncoder = EncoderLabels.FallbackFfmpegId;
            lane.Encoder = EncoderLabels.Windows;
        }
    }

    private void UseFallbackEncoder(StreamConfig config, string prior, string reason)
    {
        config.ResolvedFfmpegEncoder = EncoderLabels.FallbackFfmpegId;
        config.Encoder = EncoderLabels.Windows;
        if (_activeConfig is not null)
        {
            _activeConfig.ResolvedFfmpegEncoder = EncoderLabels.FallbackFfmpegId;
            _activeConfig.Encoder = EncoderLabels.Windows;
        }

        LastEncoderSelectionExplanation = $"{reason} Falling back to Windows (h264_mf).";
        LastEncoderSelection = new EncoderSelectionResult(
            prior,
            EncoderLabels.Windows,
            EncoderLabels.FallbackFfmpegId,
            FellBack: true,
            Explanation: LastEncoderSelectionExplanation,
            LastEncoderSelection?.Capabilities ?? Array.Empty<EncoderCapability>());
    }

    /// <summary>One relaunch on fresh pipes with h264_mf. It uses none of the reconnect attempts.</summary>
    private async Task RelaunchWithFallbackAsync(
        bool also, StreamConfig config, string ffmpeg, int generation, string streamKey, int exitCode)
    {
        try
        {
            if (also)
            {
                await RepublishAlsoAfterDisconnectAsync(config, ffmpeg, generation, streamKey, immediate: true)
                    .ConfigureAwait(false);
            }
            else
            {
                await RepublishAfterDisconnectAsync(config, ffmpeg, generation, streamKey, immediate: true)
                    .ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Stop canceled the session.
        }
        catch (Exception ex)
        {
            if (also) await MarkAlsoRepublishFailedAsync(generation, streamKey, exitCode, ex).ConfigureAwait(false);
            else await MarkRepublishFailedAsync(generation, streamKey, exitCode, ex).ConfigureAwait(false);
        }
    }

    /// <summary>Gives a relaunching second publisher new pipes on the shared bridge.</summary>
    private void ReopenVerticalPipes(StreamConfig config)
    {
        if (config.InputKind != CaptureInputKind.WindowsCapture)
        {
            return;
        }

        if (_captureBridge is not { PublishesVertical: true } bridge)
        {
            throw new InvalidOperationException("Also send to requires an active capture bridge.");
        }

        bridge.ReopenVerticalPipes();
        config.CaptureVideoPipePath = bridge.VerticalVideoPipePath;
        config.CaptureAudioPipePath = bridge.VerticalAudioPipePath;
    }
}
