using PulseCast.App.Services;
using PulseCast.Studio.Mvvm;

namespace PulseCast.Studio.ViewModels;

/// <summary>Quiet updates and local reports for one window.</summary>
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
    }

    public RelayCommand OpenReports { get; }
    public string ReportsMessage => _reportsMessage;
    public string UpdateStatus => _updater?.StatusFor(_busy()) ?? string.Empty;
    public bool HasUpdateStatus => UpdateStatus.Length > 0;
    public string UpdateNote => _updater is null
        ? "Automatic updates work in copies installed with the PulseCast installer."
        : HasUpdateStatus ? UpdateStatus
        : "PulseCast downloads updates in the background and installs them only when you are not streaming or recording.";

    internal async Task CheckForUpdatesAsync()
    {
        if (_updater is null) return;
        await _updater.CheckOnceAsync().ConfigureAwait(false);
        _post(Refresh);
    }

    internal void Refresh()
    {
        if (_updater is null) return;
        Raise(nameof(UpdateStatus));
        Raise(nameof(HasUpdateStatus));
        Raise(nameof(UpdateNote));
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
