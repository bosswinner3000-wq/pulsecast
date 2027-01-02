using System.Windows;
using Microsoft.Win32;
using PulseCast.App.Capture;

namespace PulseCast.Studio.Views;

internal static class ImagePicker
{
    internal static OpenFileDialog Create() => new()
    {
        Title = "Choose an image",
        Filter = LayerImage.PickerFilter,
        CheckFileExists = true,
        Multiselect = false,
        InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)
    };

    internal static string? Pick()
    {
        var dialog = Create();
        var owner = Application.Current?.MainWindow;
        return (owner is null ? dialog.ShowDialog() : dialog.ShowDialog(owner)) == true ? dialog.FileName : null;
    }
}
