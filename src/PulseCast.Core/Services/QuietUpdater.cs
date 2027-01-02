namespace PulseCast.App.Services;

/// <summary>Keeps the previous version and its settings after an update.</summary>
internal interface IUpdateRollbackSource
{
    /// <summary>Finishes a requested rollback. Returns the version this one can go back to, or null.</summary>
    string? ReconcileRollback();

    /// <summary>Schedules the previous version to install and relaunch once this process exits.</summary>
    void RollbackAfterExit();

    void DiscardRollback();

    /// <summary>Throws when the kept version cannot be installed.</summary>
    void ValidateRollback();

    /// <summary>True when the earlier version is running but its settings are not restored yet.</summary>
    bool RestorePending { get; }
}

/// <summary>Finds, downloads, and applies app updates.</summary>
internal interface IAppUpdateSource
{
    /// <summary>False for builds that were not installed by the installer.</summary>
    bool IsSupported { get; }

    /// <summary>Version of a verified update that is already downloaded, or null.</summary>
    string? PendingVersion { get; }

    /// <summary>Downloads and verifies a newer version. Returns it, or null when up to date.</summary>
    Task<string?> DownloadNewerAsync(CancellationToken cancellationToken);

    /// <summary>Schedules the pending update to apply once this process exits.</summary>
    void ApplyAfterExit(bool restart);
}

/// <summary>
/// Quiet update policy. Updates apply only after this process exits: at startup before any
/// session exists, or when the app closes while idle. Nothing here throws to the host.
/// </summary>
internal sealed class QuietUpdater
{
    internal const string ReadyStatus = "Update ready. It installs when you close PulseCast.";
    internal const string CheckedStatus = "Update checked and ready. It installs when you close PulseCast.";
    internal const string RollbackButtonText = "Go back";
    internal const string RollbackFailedStatus = "Couldn't go back to the previous version. Close other copies of PulseCast and try again.";
    internal const string RestoreFailedStatus = "PulseCast couldn't restore your earlier settings. It will try again next time you open it.";
    internal const string LogFileName = "updates.log";
    internal const string AttemptFileName = "update-attempt.txt";
    private const long MaxLogBytes = 64 * 1024;

    private readonly IAppUpdateSource _source;
    private readonly string _stateDirectory;
    private readonly Func<bool> _otherInstanceRunning;
    private readonly CancellationTokenSource _closing = new();
    private volatile string? _readyVersion;
    private int _checked;
    private bool _busyAtClose;
    private bool _closeSeen;
    private bool _applied;

    private readonly IUpdateRollbackSource? _rollback;
    private string? _rollbackVersion;
    private bool _rollbackRequested;
    private bool _rollbackFailed;
    private bool _updatesPaused;

    /// <summary>True when a finished rollback could not restore settings. The host should not save settings this launch.</summary>
    public bool RestoreFailed { get; private set; }

    /// <summary>True when the user asked to roll back and it was not scheduled.</summary>
    public bool RollbackNotScheduled => _rollbackRequested && !_applied;

    public QuietUpdater(IAppUpdateSource source, string stateDirectory, Func<bool> otherInstanceRunning,
        IUpdateRollbackSource? rollback = null)
    {
        _rollback = rollback;
        _source = source;
        _stateDirectory = stateDirectory;
        _otherInstanceRunning = otherInstanceRunning;
    }

    public static string DefaultStateDirectory => Path.GetDirectoryName(Capture.PipelineTelemetry.DefaultReportPath)!;

    /// <summary>One plain line for the UI, or null when there is nothing to say or a session is busy.</summary>
    public string? StatusFor(bool sessionBusy)
    {
        if (sessionBusy) return null;
        if (RestoreFailed) return RestoreFailedStatus + " " + SafeMode.Status;
        var prefix = _updatesPaused ? SafeMode.Status + " " : string.Empty;
        if (_rollbackFailed) return prefix + RollbackFailedStatus;
        if (_rollbackVersion is { } previous) return prefix + $"Go back to PulseCast {previous} and the settings you had before this update.";
        if (_updatesPaused) return SafeMode.Status;
        return _readyVersion is null ? null : _rollback is null ? ReadyStatus : CheckedStatus;
    }

    /// <summary>The plain list of checks a ready update passed. Empty when none is ready.</summary>
    public IReadOnlyList<string> PassedChecks => _readyVersion is null || _rollback is null
        ? []
        : ["The download is complete and unchanged.", "The new version started on its own.", "The new version can read settings."];

    public bool CanRollback(bool sessionBusy) => !sessionBusy && _rollbackVersion is not null && !_rollbackRequested;

    /// <summary>Call first, before settings are read, so a finished rollback restores them.</summary>
    public void BeginLaunch()
    {
        try
        {
            if (_rollback is null) return;
            if (_otherInstanceRunning())
            {
                RestoreFailed = _rollback.RestorePending;
                return;
            }
        }
        catch (Exception ex)
        {
            Log("rollback start", ex);
            try { RestoreFailed = _rollback!.RestorePending; } catch { }
            return;
        }

        for (var attempt = 0; ; attempt++)
        {
            try
            {
                _rollbackVersion = _rollback.ReconcileRollback();
                return;
            }
            catch (Exception ex)
            {
                if (attempt < 2)
                {
                    Thread.Sleep(200);
                    continue;
                }

                Log("rollback start", ex);
                try { RestoreFailed = _rollback.RestorePending; }
                catch { RestoreFailed = false; }
                return;
            }
        }
    }

    /// <summary>Safe Mode: no update is downloaded or applied, but rollback stays available.</summary>
    public void PauseUpdates() => _updatesPaused = true;

    /// <summary>Call only from a user click. On true the host closes now and then calls <see cref="TryApplyAtExit"/>.</summary>
    public bool RequestRollback(bool sessionBusy)
    {
        if (!CanRollback(sessionBusy) || _applied) return false;
        try
        {
            _rollbackFailed = _otherInstanceRunning();
            if (!_rollbackFailed) _rollback!.ValidateRollback();
        }
        catch (Exception ex)
        {
            Log("rollback", ex);
            _rollbackFailed = true;
        }

        _rollbackRequested = !_rollbackFailed;
        return _rollbackRequested;
    }

    /// <summary>The new version has proven itself, so the previous one is no longer kept.</summary>
    public void NoteCleanSession()
    {
        if (_rollbackVersion is null || _updatesPaused || _rollbackRequested) return;
        _rollbackVersion = null;
        _rollbackFailed = false;
        try
        {
            _rollback!.DiscardRollback();
        }
        catch (Exception ex)
        {
            Log("rollback cleanup", ex);
        }
    }

    /// <summary>
    /// Call before any session can start. Returns true when the host must exit now so a
    /// deferred update can apply and relaunch the app. Each version gets one such attempt,
    /// so an update that keeps failing cannot trap the app in a restart loop.
    /// </summary>
    public bool TryApplyAtStartup()
    {
        try
        {
            if (_updatesPaused || RestoreFailed || !_source.IsSupported || _source.PendingVersion is not { } version || _otherInstanceRunning())
            {
                return false;
            }

            var attempt = Path.Combine(_stateDirectory, AttemptFileName);
            if (File.Exists(attempt) && File.ReadAllText(attempt) == version)
            {
                return false;
            }

            Directory.CreateDirectory(_stateDirectory);
            File.WriteAllText(attempt, version);
            _source.ApplyAfterExit(restart: true);
            _applied = true;
            return true;
        }
        catch (Exception ex)
        {
            Log("startup apply", ex);
            return false;
        }
    }

    /// <summary>Checks once per process, in the background. Failures are only logged.</summary>
    public Task CheckOnceAsync() =>
        Interlocked.Exchange(ref _checked, 1) == 1 ? Task.CompletedTask : Task.Run(CheckCoreAsync);

    private async Task CheckCoreAsync()
    {
        try
        {
            if (_updatesPaused || !_source.IsSupported)
            {
                return;
            }

            _readyVersion = _source.PendingVersion;
            var downloaded = await _source.DownloadNewerAsync(_closing.Token).ConfigureAwait(false);
            if (downloaded is not null)
            {
                _readyVersion = downloaded;
            }
        }
        catch (OperationCanceledException) when (_closing.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            Log("check", ex);
        }
    }

    /// <summary>
    /// Call when the user first asks to close, before the host stops any session.
    /// Closing during a session defers the update to the next launch.
    /// </summary>
    public void NoteCloseRequested(bool sessionBusy)
    {
        _busyAtClose |= sessionBusy;
        _closeSeen = true;
    }

    /// <summary>Call after the host has shut down. Returns true when an update was scheduled.</summary>
    public bool TryApplyAtExit(bool sessionBusy)
    {
        _closing.Cancel();
        try
        {
            if (_rollbackRequested)
            {
                if (_applied || _busyAtClose || sessionBusy || _otherInstanceRunning()) return false;
                _rollback!.RollbackAfterExit();
                _applied = true;
                return true;
            }

            if (_updatesPaused || _applied || !_closeSeen || _busyAtClose || sessionBusy || _readyVersion is null
                || _otherInstanceRunning())
            {
                return false;
            }

            _source.ApplyAfterExit(restart: false);
            _applied = true;
            return true;
        }
        catch (Exception ex)
        {
            Log("exit apply", ex);
            return false;
        }
    }

    // Only the exception type and code are kept, so no URL or path reaches the log.
    private void Log(string stage, Exception ex)
    {
        try
        {
            Directory.CreateDirectory(_stateDirectory);
            var path = Path.Combine(_stateDirectory, LogFileName);
            var line = DiagnosticRedactor.Redact(
                $"{DateTimeOffset.UtcNow:O} {stage} failed: {ex.GetType().Name} 0x{ex.HResult:X8}") + Environment.NewLine;
            if (File.Exists(path) && new FileInfo(path).Length > MaxLogBytes)
            {
                File.WriteAllText(path, line);
            }
            else
            {
                File.AppendAllText(path, line);
            }
        }
        catch
        {
            // Logging must never disturb the app.
        }
    }
}
