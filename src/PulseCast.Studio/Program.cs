using System.Windows;
using System.Windows.Threading;
using PulseCast.App.Services;

namespace PulseCast.Studio;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        // Handles installer hooks and exits during install/uninstall, so it must run first.
        Velopack.VelopackApp.Build().SetAutoApplyOnStartup(false).Run();
        var updater = VelopackUpdateSource.CreateForInstalledApp();
        if (updater?.TryApplyAtStartup() == true) return;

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
        app.Run();

        recorder.Flush(TimeSpan.FromSeconds(2));
        if (!crashed) app.Window?.ViewModel.Maintenance.Finish();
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
