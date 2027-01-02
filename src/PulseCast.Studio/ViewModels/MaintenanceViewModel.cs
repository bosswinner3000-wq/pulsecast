using PulseCast.App.Services;
using PulseCast.Studio.Mvvm;

namespace PulseCast.Studio.ViewModels;

/// <summary>Quiet updates, rollback, Safe Mode, and local reports for one window.</summary>
public sealed class MaintenanceViewModel : ObservableObject
{
    private readonly QuietUpdater? _updater;
    private readonly Func<bool> _busy;
    private readonly Action<Action> _post;
    private string _reportsMessage = string.Empty;
    private bool _closeSeen;
    private bool _skipUpdate;

    internal MaintenanceViewModel(QuietUpdater? updater, Func<bool> busy, Action<Action> post, Func<bool> openReports)
    {
        _updater = updater;
        _busy = busy;
        _post = post;
        OpenReports = new RelayCommand(() =>
        {
            _reportsMessage = openReports() ? string.Empty : "Could not open the reports folder.";
            Raise(nameof(ReportsMessage));
        });
        RollBack = new RelayCommand(() => Confirmation?.Ask(new ConfirmationRequest(
            "Restore the previous version?",
            UpdateStatus + " PulseCast will close and restart. Settings and layouts changed since the update will be lost.",
            "Keep this version",
            "Restore and restart",
            () =>
            {
                if (_updater?.RequestRollback(_busy()) == true)
                {
                    _rollingBack = true;
                    CloseRequested?.Invoke();
                }

                Refresh();
            })), () => CanRollBack);
    }

    private bool _rollingBack;
    internal IConfirmation? Confirmation { get; set; }

    /// <summary>Rollback, a crash, and Windows shutdown close without a question.</summary>
    internal bool ClosesWithoutAsking => _rollingBack || _skipUpdate;

    public RelayCommand OpenReports { get; }
    public RelayCommand RollBack { get; }
    internal event Action? CloseRequested;

    public string ReportsMessage => _reportsMessage;
    public string UpdateStatus => _updater?.StatusFor(_busy()) ?? string.Empty;
    public bool HasUpdateStatus => UpdateStatus.Length > 0;
    public bool CanRollBack => _updater?.CanRollback(_busy()) ?? false;
    public string PassedChecks => UpdateStatus == QuietUpdater.CheckedStatus
        ? string.Join("\n", _updater!.PassedChecks.Select(c => "✓ " + c))
        : string.Empty;
    public bool HasPassedChecks => PassedChecks.Length > 0;
    public string UpdateNote => _updater is null
        ? "Automatic updates work in copies installed with the PulseCast installer."
        : HasUpdateStatus ? UpdateStatus
        : "PulseCast downloads updates in the background and installs them only when you are not streaming or recording.";

    /// <summary>Runs before settings are read. Returns true when the app must exit so an update can apply.</summary>
    internal static bool BeginLaunch(QuietUpdater updater, string stateDirectory, bool otherInstance, bool safeModeRequested)
    {
        updater.BeginLaunch();
        if (!otherInstance && SafeMode.Begin(stateDirectory, updater.RestoreFailed || safeModeRequested))
        {
            updater.PauseUpdates();
        }
        else if (updater.RestoreFailed)
        {
            SafeMode.IsActive = true;
            updater.PauseUpdates();
        }

        if (!updater.TryApplyAtStartup()) return false;
        SafeMode.MarkStarted();
        return true;
    }

    internal void Watch(StreamSessionController session)
    {
        if (_updater is null) return;
        session.CleanSessionCompleted += () =>
        {
            _updater.NoteCleanSession();
            Refresh();
        };
    }

    internal async Task CheckForUpdatesAsync()
    {
        if (_updater is null) return;
        await _updater.CheckOnceAsync().ConfigureAwait(false);
        _post(Refresh);
    }

    internal void Refresh()
    {
        if (_updater is null) return;
        foreach (var name in new[] { nameof(UpdateStatus), nameof(HasUpdateStatus), nameof(UpdateNote), nameof(CanRollBack), nameof(PassedChecks), nameof(HasPassedChecks) })
        {
            Raise(name);
        }

        RollBack.RaiseCanExecuteChanged();
    }

    /// <summary>Call before the session stops, so closing while live defers the update.</summary>
    internal void NoteClosing()
    {
        if (_closeSeen) return;
        _closeSeen = true;
        _updater?.NoteCloseRequested(_busy() || _skipUpdate);
    }

    /// <summary>Leaves any update for the next launch, as during Windows shutdown or after a crash.</summary>
    internal void SkipUpdate() => _skipUpdate = true;

    internal bool Finish() => _updater?.TryApplyAtExit(_skipUpdate) ?? false;
}
