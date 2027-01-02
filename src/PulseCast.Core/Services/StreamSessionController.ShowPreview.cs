using PulseCast.App.Models;

namespace PulseCast.App.Services;

internal sealed partial class StreamSessionController
{
    private int _hides;

    /// <summary>Cancels a pending restore when hiding is asked for again.</summary>
    internal void KeepCovered() => _hides++;

    /// <summary>True when the cover can be lifted for the local preview.</summary>
    public bool CanShowPreviewAgain => !IsBusy && StopInFlight.IsCompleted && _privacyStopError is null;

    /// <summary>
    /// Lifts the privacy cover for the local preview only. For an explicit click on the PC;
    /// never call it from a remote or phone command. Starts no session and restores no replay.
    /// Returns false when the cover must stay.
    /// </summary>
    public async Task<bool> ShowPreviewAgainAsync()
    {
        if (!CanShowPreviewAgain) return false;
        var generation = Generation;
        var hides = _hides;
        bool Unchanged() => generation == Generation && hides == _hides && CanShowPreviewAgain;

        // A preview sync from before the hide must finish while the cover is still up.
        var release = ReleaseForPreviewAsync(PreviewSettled, Unchanged);
        PreviewSettled = release;
        if (!await release.ConfigureAwait(true)) return false;

        _privacyEnded = false;
        _previewAttempted = false;
        _previewedSession = null;
        PreviewUnavailable = false;
        return true;
    }

    private async Task<bool> ReleaseForPreviewAsync(Task previous, Func<bool> unchanged)
    {
        await previous.ConfigureAwait(true);
        try
        {
            return unchanged() && await _service.ReleaseCoverForPreviewAsync(unchanged).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return false;
        }
    }
}

public sealed partial class StreamService
{
    /// <summary>Waits until hidden capture is gone, then lifts the cover over an empty preview.</summary>
    internal async Task<bool> ReleaseCoverForPreviewAsync(Func<bool> unchanged)
    {
        await _gate.WaitAsync().ConfigureAwait(true);
        try
        {
            if (_disposed || _startInFlight || _captureSession is not null || Lanes.AnyBusy
                || Status is StreamStatus.Starting or StreamStatus.Running or StreamStatus.Reconnecting
                || !unchanged())
            {
                return false;
            }

            await StopPreviewCoreAsync().ConfigureAwait(true);
            if (!unchanged()) return false;

            DetachPreviewOutputs();
            Replay.Flush();
            Preview.ClearStoredFrame();
            VerticalPreview.ClearStoredFrame();
            ReleasePrivacyCover();
            return true;
        }
        finally
        {
            try { _gate.Release(); } catch (ObjectDisposedException) { /* dispose raced */ }
        }
    }
}
