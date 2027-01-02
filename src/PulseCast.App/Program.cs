using System.Windows.Forms;

namespace PulseCast.App;

internal static class Program
{
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        if (!Services.AppDataPaths.Initialize())
        {
            MessageBox.Show(
                "PulseCast couldn't open its settings folder. Close any other copy of PulseCast, check that your disk has free space, and try again. Your saved settings and keys were not changed.",
                "PulseCast",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
            return;
        }

        Application.Run(new MainForm());
    }
}
