using System.Windows.Forms;

namespace PulseCast.App;

internal static class Program
{
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        Services.AppDataPaths.Initialize();
        Application.Run(new MainForm());
    }
}
