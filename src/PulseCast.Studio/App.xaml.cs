using System.Windows;
using PulseCast.App.Services;

namespace PulseCast.Studio;

public partial class App : Application
{
    internal QuietUpdater? Updater { get; init; }
    internal SessionReportRecorder? Recorder { get; init; }
    internal MainWindow? Window { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        if (!AppDataPaths.Initialize())
        {
            MessageBox.Show(
                "PulseCast couldn't open its settings folder. Close any other copy of PulseCast, check that your disk has free space, and try again. Your saved settings and keys were not changed.",
                "PulseCast", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        base.OnStartup(e);
        // Built here so a failed start never touches settings or keys in the fallback folder.
        MainWindow = Window = new MainWindow(new StreamService { ReportRecorder = Recorder }, Updater);
        MainWindow.Show();
    }
}
