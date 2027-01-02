using System.Diagnostics;
using PulseCast.App.Services;
using PulseCast.Studio.Mvvm;

namespace PulseCast.Studio.ViewModels;

/// <summary>Protection against accidental stops, closes, and rollbacks, and the way back from hiding.</summary>
public sealed partial class ShellViewModel
{
    public const string ShowPreviewHelp = "Turns your screen and camera back on for the preview only. This does not start streaming.";

    private const string HiddenNotice = "Everything is hidden.";
    private bool _restoringPreview;
    private bool _closeConfirmed;
    private bool _askingToClose;
    private TimeSpan? _startedAt;

    public ConfirmationViewModel Confirmation { get; } = new();

    /// <summary>How long after a start the window's Stop button ignores clicks.</summary>
    internal TimeSpan StopGuard { get; set; }

    internal Func<TimeSpan> Clock { get; set; } = () => Stopwatch.GetElapsedTime(0);

    /// <summary>Whether closing the window during a session asks first.</summary>
    internal bool AskBeforeClosing { get; set; }

    internal event Action? CloseConfirmed;

    public RelayCommand GoLiveButton { get; private set; } = null!;
    public RelayCommand ShowPreviewAgain { get; private set; } = null!;

    public string HideLabel => !IsRunning || !StreamSessionController.EndStreamOnPrivacyOff ? HideEverythingLabel
        : RecordsOnly ? "Hide and end recording" : "Hide and end stream";

    public bool CanOfferPreview => _hidden && _editing && !_stopping && _session.CanShowPreviewAgain;
    public bool ShowCollapsedStop => IsRunning && !IsDestinationOpen;

    private void ConnectSafety()
    {
        GoLiveButton = RelayCommand.Async(ClickGoLiveAsync, () => GoLive.CanExecute(null));
        GoLive.CanExecuteChanged += (_, _) => GoLiveButton.RaiseCanExecuteChanged();
        ShowPreviewAgain = RelayCommand.Async(ShowPreviewAgainAsync, () => CanOfferPreview && !_restoringPreview && !_closed);
        Confirmation.Changed += () => Raise(nameof(IsShellEnabled));
        Maintenance.Confirmation = Confirmation;
        PropertyChanged += (_, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(IsRunning) or nameof(IsHidden) or nameof(GoLiveLabel):
                    RefreshSafety();
                    break;
                case nameof(IsDestinationOpen):
                    Raise(nameof(ShowCollapsedStop));
                    break;
            }
        };
    }

    private void RefreshSafety()
    {
        if (ShowPreviewAgain is null) return;
        if (_askingToClose && !SessionNeedsAsking) CancelConfirmation();
        if (!Maintenance.CanRollBack && Confirmation.IsOpen && !_askingToClose) CancelConfirmation();
        RaiseAll(nameof(ShowsAlsoSrtUndoShortcut), nameof(HideLabel), nameof(CanOfferPreview), nameof(ShowCollapsedStop));
        ShowPreviewAgain.RaiseCanExecuteChanged();
    }

    private void CancelConfirmation()
    {
        _askingToClose = false;
        Confirmation.Cancel();
    }

    private Task ClickGoLiveAsync()
    {
        if (IsRunning && _startedAt is { } started && Clock() - started < StopGuard) return Task.CompletedTask;
        return ToggleSessionAsync();
    }

    private async Task ShowPreviewAgainAsync()
    {
        _restoringPreview = true;
        ShowPreviewAgain.RaiseCanExecuteChanged();
        bool restored;
        try { restored = await _session.ShowPreviewAgainAsync(); }
        finally { _restoringPreview = false; }
        if (_closed) return;
        if (!restored || IsRunning || _stopping || _session.IsBusy || _service.Studio.IsPrivacyCoverVisible)
        {
            // Keep the engine covered when the window still says everything is hidden.
            if (restored && _hidden && !_service.Studio.IsPrivacyCoverVisible) _session.TurnPrivacyOff();
            RefreshSafety();
            return;
        }

        if (_notice is not null && _notice == _commandNotice) _notice = _commandNotice = null;
        if (_notice is not null)
        {
            _notice = _notice.Replace(HiddenNotice, string.Empty).Trim();
            if (_notice.Length == 0) _notice = null;
        }

        SetHidden(false);
        RefreshReadiness();
    }

    private bool SessionNeedsAsking => !_closed && !_stopping && (_session.IsBusy || IsRunning) && _session.StopInFlight.IsCompleted;

    /// <summary>Returns true when closing should wait for an answer.</summary>
    internal bool HoldClose()
    {
        if (!AskBeforeClosing || _closeConfirmed || Maintenance.ClosesWithoutAsking || !SessionNeedsAsking) return false;
        if (_askingToClose && Confirmation.IsOpen) return true;
        _askingToClose = true;
        var what = RecordsOnly ? "recording" : "streaming";
        ((IConfirmation)Confirmation).Ask(new ConfirmationRequest(
            $"End {what} and close?",
            $"Closing PulseCast ends your {(RecordsOnly ? "recording" : "stream")}.",
            $"Keep {what}",
            $"End {what} and close",
            () =>
            {
                _askingToClose = false;
                _closeConfirmed = true;
                CloseConfirmed?.Invoke();
            }));
        return true;
    }
}
