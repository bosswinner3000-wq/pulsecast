using System.Windows.Forms;

namespace PulseCast.App;

internal static class Program
{
    [STAThread]
    static void Main()
    {
        // Handles installer hooks and exits during install/uninstall, so it must run first.
        Velopack.VelopackApp.Build().SetAutoApplyOnStartup(false).Run();
        var updater = Services.VelopackUpdateSource.CreateForInstalledApp();
        if (updater?.TryApplyAtStartup() == true)
        {
            return;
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
            return;
        }

        var recorder = new Services.SessionReportRecorder(reports);
        var form = MainForm.CreateWithSavedLayouts(new Services.StreamService { ReportRecorder = recorder });
        using var updates = updater is null ? null : new UI.QuietUpdateHost(form, updater);
        updates?.Start();
        Application.Run(form);
        recorder.Flush(TimeSpan.FromSeconds(2));
        updates?.Finish();
    }
}
