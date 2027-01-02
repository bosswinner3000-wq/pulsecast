using PulseCast.App.Capture;
using PulseCast.App.Models;

namespace PulseCast.App.Services;

/// <summary>Preview before going live. None of this affects IsBusy, IsActive, or BlocksUpdate.</summary>
internal sealed partial class StreamSessionController
{
    internal const string PreviewFailedMessage = "Preview is not available. Choose your screen again, or go live without it.";

    private CaptureSourceChoice? _previewSource;
    private CaptureSourceChoice? _previewedSource;
    private CompositionMode _previewMode;
    private bool _previewWanted;
    private bool _previewAttempted;
    private CaptureSession? _previewedSession;
    private int _previewConsumed = -1;

    /// <summary>Completes when the latest preview change has been applied. Never faults.</summary>
    public Task PreviewSettled { get; private set; } = Task.CompletedTask;

    public bool IsPreviewing => _service.IsPreviewing;

    /// <summary>
    /// Call instead of <see cref="CheckReadiness(StreamConfig, bool)"/> to also keep the preview
    /// in step with the chosen source. The preview returns after a stream ends, but stays off
    /// after privacy off until the next Go live.
    /// </summary>
    public SessionReadiness CheckReadiness(StreamConfig config, CaptureSourceChoice? source)
    {
        var readiness = CheckReadiness(config, source is not null);
        UpdatePreview(config, source);
        return readiness;
    }

    private void UpdatePreview(StreamConfig config, CaptureSourceChoice? source)
    {
        _previewSource = source;
        _previewMode = config.CompositionMode;
        _previewWanted = source is not null && config.InputKind == CaptureInputKind.WindowsCapture;
        if (!IsBusy) QueuePreviewSync();
    }

    private void QueuePreviewSync()
    {
        if (!_previewWanted && _previewedSource is null) return;
        PreviewSettled = SyncPreviewAsync(PreviewSettled);
    }

    private async Task SyncPreviewAsync(Task previous)
    {
        await previous.ConfigureAwait(true);
        try
        {
            if (IsBusy) return;
            var wanted = _previewWanted ? _previewSource : null;
            if (wanted is null)
            {
                _previewedSource = null;
                _previewAttempted = false;
                PreviewUnavailable = false;
                if (_service.IsPreviewing) await _service.StopPreviewAsync().ConfigureAwait(true);
                return;
            }

            // One attempt per choice, so a closed window is not retried on every keystroke.
            if (_previewAttempted && SameSource(wanted, _previewedSource)
                && (_previewConsumed == Generation
                    || (_previewedSession is not null && ReferenceEquals(_previewedSession, _service.PreviewSession)))) return;
            if (_service.Preview.IsPrivacyCoverVisible || !_captureSupported()) return;

            _previewedSource = wanted;
            _previewAttempted = true;
            PreviewUnavailable = false;
            _previewedSession = null;
            _previewConsumed = Generation;
            CaptureSession session;
            try
            {
                session = wanted.Create(new StreamConfig { InputKind = CaptureInputKind.WindowsCapture }, _service.Mixer);
            }
            catch (Exception)
            {
                // The previous source must not stay on screen in place of this one.
                await _service.StopPreviewAsync().ConfigureAwait(true);
                throw;
            }

            var started = await _service.StartPreviewAsync(session, wanted.Width, wanted.Height, _previewMode)
                .ConfigureAwait(true);
            if (started)
            {
                _previewedSession = session;
            }
            else if (_service.LastPreviewFailure is not null && !IsBusy && !_service.Preview.IsPrivacyCoverVisible)
            {
                ReportPreviewFailure();
            }
            else
            {
                _previewAttempted = false;
            }
        }
        catch (Exception)
        {
            ReportPreviewFailure();
        }
    }

    /// <summary>True when the chosen source could not be previewed or closed while previewing.</summary>
    public bool PreviewUnavailable { get; private set; }

    private void ReportPreviewFailure()
    {
        PreviewUnavailable = true;
        _view.ActivityText = PreviewFailedMessage;
    }

    /// <summary>Call on the UI thread after <see cref="StreamService.PreviewEnded"/>.</summary>
    public void NotePreviewEnded()
    {
        if (!IsBusy && _previewWanted && _previewAttempted && !_service.IsPreviewing
            && _service.LastPreviewFailure is not null && !_service.Preview.IsPrivacyCoverVisible)
        {
            ReportPreviewFailure();
        }
    }

    private static bool SameSource(CaptureSourceChoice? a, CaptureSourceChoice? b) =>
        a is not null && b is not null
        && (ReferenceEquals(a, b) || (a.Identity is not null && ReferenceEquals(a.Identity, b.Identity)));

    /// <summary>Returns the running preview session when Go live can continue it.</summary>
    private CaptureSession? PreviewFor(CaptureSourceChoice source) =>
        SameSource(source, _previewedSource) && _service.PreviewSession is { HasFatalFault: false } session
            && ReferenceEquals(session, _previewedSession)
            && !session.Privacy.IsPrivacyOff
            ? session
            : null;

    private async Task ContinuePreviewAsync(StreamConfig config, CaptureSourceChoice source, CaptureSession session)
    {
        // Viewers get the canvas shown in the preview, even if the window was resized since.
        if (session.PreviewPump is { } pump)
        {
            config.CaptureWidth = pump.VideoWidth;
            config.CaptureHeight = pump.VideoHeight;
        }

        if (source.CreateAudio is not null)
        {
            var (microphone, loopback) = source.CreateAudio(config);
            await session.ReplaceAudioAsync(microphone, loopback).ConfigureAwait(true);
        }

        await _service.StartAsync(config, CancellationToken.None, session, ownsCaptureSession: true)
            .ConfigureAwait(true);
    }
}
