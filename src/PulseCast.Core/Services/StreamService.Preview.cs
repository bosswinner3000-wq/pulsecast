using PulseCast.App.Capture;
using PulseCast.App.Models;

namespace PulseCast.App.Services;

/// <summary>
/// Capture without an output, so the preview is live before Go live. It never changes
/// <see cref="Status"/>, the lanes, or the generation, and feeds no replay or other output.
/// </summary>
public sealed partial class StreamService
{
    internal const double PreviewFrameRate = 30;

    private volatile CaptureSession? _previewSession;
    private Action? _previewFaultHandler;

    /// <summary>True while capture runs for the preview only.</summary>
    public bool IsPreviewing => _previewSession is not null;

    internal CaptureSession? PreviewSession => _previewSession;

    /// <summary>Raised on a background thread when a running preview ends because its source closed.</summary>
    internal event Action? PreviewEnded;

    /// <summary>Why the last preview ended on its own, or null.</summary>
    public string? LastPreviewFailure { get; private set; }

    /// <summary>
    /// Starts capturing for the preview. The service owns <paramref name="session"/> from here on,
    /// also when this returns false. Pass the same session to <see cref="StartAsync"/> to go live
    /// without restarting the screen or cameras. Refused while busy or while privacy is off.
    /// </summary>
    public async Task<bool> StartPreviewAsync(
        CaptureSession session,
        int width = 0,
        int height = 0,
        CompositionMode compositionMode = CompositionMode.Letterbox)
    {
        ArgumentNullException.ThrowIfNull(session);
        var gateHeld = false;
        var started = false;
        try
        {
            await _gate.WaitAsync().ConfigureAwait(false);
            gateHeld = true;
            if (_disposed || _startInFlight || _captureSession is not null || Lanes.AnyBusy
                || Status is StreamStatus.Starting or StreamStatus.Running or StreamStatus.Reconnecting
                || PreviewBlockedByPrivacy)
            {
                return false;
            }

            await StopPreviewCoreAsync().ConfigureAwait(false);
            if (PreviewBlockedByPrivacy)
            {
                return false;
            }

            // Only a start that threw can leave outputs attached while idle.
            DetachPreviewOutputs();
            LastPreviewFailure = null;
            _previewSession = session;
            started = true;
            _previewFaultHandler = () => _ = EndFaultedPreviewAsync(session);
            session.CaptureFaulted += _previewFaultHandler;

            var pump = new CapturePipeBridge(
                session,
                BgraScaler.EvenFloor(width > 0 ? width : Math.Max(2, session.Video?.Width ?? 1280)),
                BgraScaler.EvenFloor(height > 0 ? height : Math.Max(2, session.Video?.Height ?? 720)),
                PreviewFrameRate,
                compositionMode,
                Preview,
                Layers,
                Vertical,
                VerticalPreview);
            session.PreviewPump = pump;
            pump.BeginPreview(PreviewFrameRate);
            await session.StartPreviewAsync().ConfigureAwait(false);
            if (PreviewBlockedByPrivacy)
            {
                session.PrivacyOff();
            }
            else
            {
                _cameraPump = CameraFrames;
                await CameraFrames.StartAsync(session.Privacy, session.Copies).ConfigureAwait(false);
            }

            if (PreviewBlockedByPrivacy || session.HasFatalFault || session.Video is { IsClosed: true })
            {
                if (!PreviewBlockedByPrivacy || session.HasFatalFault)
                {
                    LastPreviewFailure = session.LastFailure ?? "The screen or window is closed.";
                }

                await StopPreviewCoreAsync().ConfigureAwait(false);
                return false;
            }

            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            LastPreviewFailure = DiagnosticRedactor.RedactException(ex);
            if (started)
            {
                await StopPreviewCoreAsync().ConfigureAwait(false);
            }

            return false;
        }
        finally
        {
            if (!started)
            {
                try { await session.DisposeAsync().ConfigureAwait(false); } catch { /* ignore */ }
            }

            if (gateHeld)
            {
                try { _gate.Release(); } catch (ObjectDisposedException) { /* dispose raced */ }
            }
        }
    }

    /// <summary>Releases the screen and cameras used by the preview. A live session is left alone.</summary>
    public async Task StopPreviewAsync()
    {
        try
        {
            await _gate.WaitAsync().ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
            return;
        }

        try
        {
            await StopPreviewCoreAsync().ConfigureAwait(false);
        }
        finally
        {
            try { _gate.Release(); } catch (ObjectDisposedException) { /* dispose raced */ }
        }
    }

    private bool PreviewBlockedByPrivacy => _privacyEnding || Preview.IsPrivacyCoverVisible;

    /// <summary>The studio cover is raised only by <see cref="PrivacyOff"/>, never by a closed source.</summary>
    private bool PreviewHiddenByUser => _privacyEnding || Studio.IsPrivacyCoverVisible;

    /// <summary>Hides the preview now and releases its devices in the background.</summary>
    private void HidePreview()
    {
        if (_previewSession is not { } session) return;
        session.PrivacyOff();
        _ = ReleaseHiddenPreviewAsync(session);
    }

    private async Task ReleaseHiddenPreviewAsync(CaptureSession session)
    {
        try
        {
            await Task.Yield();
            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (ReferenceEquals(_previewSession, session))
                {
                    await StopPreviewCoreAsync().ConfigureAwait(false);
                }
            }
            finally
            {
                _gate.Release();
            }
        }
        catch
        {
            // Best effort; the cover is already up and the next stop retries.
        }
    }

    private async Task EndFaultedPreviewAsync(CaptureSession session)
    {
        if (!ReferenceEquals(_previewSession, session)) return;
        LastPreviewFailure = session.LastFailure ?? "The screen or window is closed.";
        await ReleaseHiddenPreviewAsync(session).ConfigureAwait(false);
        try { PreviewEnded?.Invoke(); } catch { /* a listener must not fault teardown */ }
    }

    private void DetachPreviewSession()
    {
        if (_previewSession is { } session && _previewFaultHandler is not null)
        {
            session.CaptureFaulted -= _previewFaultHandler;
        }

        _previewFaultHandler = null;
        _previewSession = null;
    }

    /// <summary>Caller holds <c>_gate</c>.</summary>
    private async Task StopPreviewCoreAsync()
    {
        if (_previewSession is not { } session) return;
        DetachPreviewSession();
        // Stop the pump before closing the gate, or it would cover the preview.
        await EndPreviewPumpAsync(session).ConfigureAwait(false);
        session.Privacy.PrivacyOff(session.VideoQueue);
        if (_cameraPump is not null)
        {
            try { await _cameraPump.StopAsync().ConfigureAwait(false); } catch { /* ignore */ }
            _cameraPump = null;
        }

        if (!PreviewHiddenByUser)
        {
            Preview.ResetIdle();
            VerticalPreview.ResetIdle();
        }

        // Checked after the reset too, so a hide that raced it still wins.
        if (PreviewHiddenByUser)
        {
            // Only the next Go live lifts a cover the user asked for.
            Preview.ShowPrivacyCover();
            VerticalPreview.ShowPrivacyCover();
        }
        try { await session.DisposeAsync().ConfigureAwait(false); } catch { /* ignore */ }
    }

    private static async Task EndPreviewPumpAsync(CaptureSession session)
    {
        if (session.PreviewPump is { } pump)
        {
            try { await pump.DiscardPreviewAsync().ConfigureAwait(false); } catch { /* ignore */ }
            session.PreviewPump = null;
        }

        session.HeldScreen = null;
    }

    /// <summary>Caller holds <c>_gate</c>. True when the running preview becomes this session's capture.</summary>
    private async Task<bool> TakeOverPreviewAsync(CaptureSession session)
    {
        if (_previewSession is null) return false;
        if (!ReferenceEquals(_previewSession, session))
        {
            await StopPreviewCoreAsync().ConfigureAwait(false);
            return false;
        }

        _captureSession = session;
        _ownsCaptureSession = true;
        session.CaptureFaulted += OnCaptureFaulted;
        DetachPreviewSession();
        return true;
    }
}
