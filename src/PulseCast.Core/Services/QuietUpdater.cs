namespace PulseCast.App.Services;

/// <summary>Finds, downloads, and applies app updates. Milestone 6.2 can wrap this for staging and rollback.</summary>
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

    public QuietUpdater(IAppUpdateSource source, string stateDirectory, Func<bool> otherInstanceRunning)
    {
        _source = source;
        _stateDirectory = stateDirectory;
        _otherInstanceRunning = otherInstanceRunning;
    }

    public static string DefaultStateDirectory => Path.GetDirectoryName(Capture.PipelineTelemetry.DefaultReportPath)!;

    /// <summary>One plain line for the UI, or null when there is nothing to say or a session is busy.</summary>
    public string? StatusFor(bool sessionBusy) =>
        !sessionBusy && _readyVersion is not null ? ReadyStatus : null;

    /// <summary>
    /// Call before any session can start. Returns true when the host must exit now so a
    /// deferred update can apply and relaunch the app. Each version gets one such attempt,
    /// so an update that keeps failing cannot trap the app in a restart loop.
    /// </summary>
    public bool TryApplyAtStartup()
    {
        try
        {
            if (!_source.IsSupported || _source.PendingVersion is not { } version || _otherInstanceRunning())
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
            if (!_source.IsSupported)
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
            if (_applied || !_closeSeen || _busyAtClose || sessionBusy || _readyVersion is null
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
