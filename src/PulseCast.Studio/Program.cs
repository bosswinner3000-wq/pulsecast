using System.Windows;
using System.Windows.Threading;
using PulseCast.App.Services;

namespace PulseCast.Studio;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        // An older version runs this copy from a side folder to check it before updating.
        if (StagedUpdateCheck.IsRequested(args)) return StagedUpdateCheck.RunSelfCheck(args);

        // Handles installer hooks and exits during install/uninstall, so it must run first.
        Velopack.VelopackApp.Build().SetAutoApplyOnStartup(false).Run();

        // Released on every return below. Velopack relaunches only after this process exits.
        using var instance = SingleInstance.TryAcquire(
            SingleInstance.DataDirectoryFor(AppContext.BaseDirectory,
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)),
            SingleInstance.RelaunchWait);
        if (instance is null)
        {
            MessageBox.Show(SingleInstance.AlreadyOpenMessage, "PulseCast", MessageBoxButton.OK, MessageBoxImage.Information);
            return 0;
        }

        var updater = VelopackUpdateSource.CreateForInstalledApp();
        if (updater is not null && ViewModels.MaintenanceViewModel.BeginLaunch(updater, QuietUpdater.DefaultStateDirectory,
                VelopackUpdateSource.OtherInstanceRunning(), System.Windows.Input.Keyboard.Modifiers.HasFlag(System.Windows.Input.ModifierKeys.Shift)))
        {
            return 0;
        }

        var reports = new LocalReports(LocalReports.DefaultFolder);
        reports.InstallProcessHandlers();
        var recorder = new SessionReportRecorder(reports);

        var app = new App { Updater = updater, Recorder = recorder };
        var crashed = false;
        app.DispatcherUnhandledException += (_, e) =>
        {
            e.Handled = true;
            if (crashed) return;
            crashed = true;
            HandleCrash(app, reports, e.Exception);
        };
        app.SessionEnding += (_, _) => (app.MainWindow as MainWindow)?.ViewModel.Maintenance.SkipUpdate();
        // A crash shortly after the window opens still counts as a failed start.
        var started = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        started.Tick += (_, _) =>
        {
            started.Stop();
            if (!crashed && app.Window is not null) SafeMode.MarkStarted();
        };
        started.Start();
        app.Run();

        if (!crashed && app.Window is not null) SafeMode.MarkStarted();
        recorder.Flush(TimeSpan.FromSeconds(2));
        if (crashed) return 1;
        app.Window?.ViewModel.Maintenance.Finish();
        if (updater?.RollbackNotScheduled == true)
        {
            MessageBox.Show("PulseCast couldn't go back to the previous version. Your settings were not changed. Open PulseCast to try again.",
                "PulseCast", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        return 0;
    }

    private static void HandleCrash(App app, LocalReports reports, Exception error)
    {
        reports.WriteCrash(error, CrashSource.UiThread);
        var window = app.Window;
        window?.ViewModel.Maintenance.SkipUpdate();
        // Stop the session before the message appears, so nothing keeps streaming unseen.
        var stop = window?.ViewModel.ShutdownAsync() ?? Task.CompletedTask;
        app.Dispatcher.BeginInvoke(DispatcherPriority.Background, async () =>
        {
            await Task.WhenAny(stop, Task.Delay(TimeSpan.FromSeconds(10)));
            MessageBox.Show("PulseCast ran into a problem and has to close. Open PulseCast again to continue.",
                "PulseCast", MessageBoxButton.OK, MessageBoxImage.Error);
            app.Shutdown(1);
        });
    }
}
