using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.Win32;

namespace PulseCast.Studio.Views;

internal interface IRecordingFolders
{
    /// <summary>The chosen folder, or null when cancelled.</summary>
    string? Pick(string current);
    bool Open(string folder);
}

internal sealed class FolderPicker : IRecordingFolders
{
    public string? Pick(string current)
    {
        var dialog = new OpenFolderDialog { Title = "Choose a folder for recordings", Multiselect = false };
        if (Directory.Exists(current)) dialog.InitialDirectory = current;
        var owner = Application.Current?.MainWindow;
        return (owner is null ? dialog.ShowDialog() : dialog.ShowDialog(owner)) == true ? dialog.FolderName : null;
    }

    public bool Open(string folder)
    {
        // Only an existing folder is handed to the shell.
        if (!Path.IsPathFullyQualified(folder) || !Directory.Exists(folder)) return false;
        try
        {
            using var _ = Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return false;
        }
    }
}
