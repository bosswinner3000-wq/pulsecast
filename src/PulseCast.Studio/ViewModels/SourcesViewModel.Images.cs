using PulseCast.App.Capture;
using PulseCast.Studio.Mvvm;

namespace PulseCast.Studio.ViewModels;

public sealed partial class SourcesViewModel
{
    private RelayCommand? _chooseImage;

    /// <summary>Asks for a picture file and returns its path, or null when cancelled.</summary>
    internal Func<string?> PickImage { get; set; } = Views.ImagePicker.Pick;

    public bool IsImage => _graph.Selected?.Kind == PreviewLayerKind.Image;

    public RelayCommand ChooseImage => _chooseImage ??= new RelayCommand(() =>
    {
        if (_graph.Selected is { Kind: PreviewLayerKind.Image } layer && PickImage() is { } path && !_disposed)
        {
            _graph.SetImage(layer.Id, path);
            Refresh();
        }
    });

    private bool AddImage()
    {
        if (PickImage() is not { } path || _disposed) return false;
        _graph.AddImage(path);
        return true;
    }

    private static string DescribeImage(PreviewLayer layer) =>
        layer.Image is null ? "This source shows a plain color block. Choose an image to replace it."
        : layer.IsImageLoading ? "Loading image…"
        : layer.ImageIssue is { } issue ? issue + " Viewers won't see this source until then."
        : string.Empty;
}
