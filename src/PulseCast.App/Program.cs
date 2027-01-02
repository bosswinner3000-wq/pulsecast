using System.Windows.Forms;
using PulseCast.App.Services;

namespace PulseCast.App;

internal static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        // An older version runs this copy from a side folder to check it before updating.
        if (StagedUpdateCheck.IsRequested(args))
        {
            return StagedUpdateCheck.RunSelfCheck(args);
        }

        // Handles installer hooks and exits during install/uninstall, so it must run first.
        Velopack.VelopackApp.Build().SetAutoApplyOnStartup(false).Run();
        var updater = VelopackUpdateSource.CreateForInstalledApp();
        if (updater is not null)
        {
            updater.BeginLaunch();
            if (!VelopackUpdateSource.OtherInstanceRunning()
                && SafeMode.Begin(QuietUpdater.DefaultStateDirectory,
                    updater.RestoreFailed || Control.ModifierKeys.HasFlag(Keys.Shift)))
            {
                updater.PauseUpdates();
            }
            else if (updater.RestoreFailed)
            {
                SafeMode.IsActive = true;
                updater.PauseUpdates();
            }

            if (updater.TryApplyAtStartup())
            {
                SafeMode.MarkStarted();
                return 0;
            }
        }

        ApplicationConfiguration.Initialize();
        var reports = new Services.LocalReports(Services.LocalReports.DefaultFolder);
        reports.InstallProcessHandlers();
        UI.ReportsLink.InstallUiHandler(reports);
        if (!Services.AppDataPaths.Initialize())
        {
            MessageBox.Show(
                "PulseCast couldn't open its settings folder. Close any other copy of PulseCast, check that your disk has free space, and try again. Your saved settings and keys were not changed.",
                "PulseCast",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
            return 0;
        }

        var recorder = new Services.SessionReportRecorder(reports);
        var form = MainForm.CreateWithSavedLayouts(new Services.StreamService { ReportRecorder = recorder });
        using var updates = updater is null ? null : new UI.QuietUpdateHost(form, updater);
        updates?.Start();
        // A crash shortly after the window opens still counts as a failed start.
        using var started = new System.Windows.Forms.Timer { Interval = 10_000 };
        started.Tick += (_, _) => { started.Stop(); SafeMode.MarkStarted(); };
        started.Start();
        Application.Run(form);
        SafeMode.MarkStarted();
        recorder.Flush(TimeSpan.FromSeconds(2));
        updates?.Finish();
        if (updater?.RollbackNotScheduled == true)
        {
            MessageBox.Show(
                "PulseCast couldn't go back to the previous version. Your settings were not changed. Open PulseCast to try again.",
                "PulseCast", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        return 0;
    }
}
