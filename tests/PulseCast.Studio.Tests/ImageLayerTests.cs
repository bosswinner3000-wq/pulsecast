using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PulseCast.App.Capture;
using PulseCast.App.Models;
using PulseCast.App.Services;
using PulseCast.Studio.ViewModels;
using Xunit;

namespace PulseCast.Studio.Tests;

[Collection("WPF")]
public class ImageLayerTests
{
    private static void Run(Action<Rig> test) => Sta.Run(() =>
    {
        using var rig = new Rig();
        test(rig);
    });

    private static string Png(string name = "logo.png")
    {
        var path = Path.Combine(AppDataPaths.DataDirectory, name);
        var pixels = new byte[8 * 8 * 4];
        for (var i = 0; i < pixels.Length; i += 4) (pixels[i + 2], pixels[i + 3]) = (220, 255);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(8, 8, 96, 96, PixelFormats.Bgra32, null, pixels, 32)));
        using var file = File.Create(path);
        encoder.Save(file);
        return path;
    }

    private static void AddImage(SourcesViewModel s, string? path)
    {
        s.PickImage = () => path;
        s.AddChoices.Single(c => c.Label == "Image").Add.Execute(null);
        Settle(s);
    }

    private static void Settle(SourcesViewModel s)
    {
        foreach (var l in s.Graph.Layers) Rig.Wait(l.ImageLoad);
        Rig.Pump();
    }

    private static void Layout(FrameworkElement e, double w, double h)
    {
        for (var i = 0; i < 2; i++)
        {
            Rig.Pump();
            e.Measure(new Size(w, h));
            e.Arrange(new Rect(0, 0, w, h));
            e.UpdateLayout();
        }
    }

    private static byte[] Render(FrameworkElement e, int w, int h)
    {
        var bitmap = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(e);
        var pixels = new byte[w * h * 4];
        bitmap.CopyPixels(pixels, w * 4, 0);
        return pixels;
    }

    [Fact]
    public void Picker_OffersCommonPictures() => Run(_ =>
    {
        var dialog = PulseCast.Studio.Views.ImagePicker.Create();
        Assert.Contains("*.png", dialog.Filter);
        Assert.Contains("*.jpg", dialog.Filter);
        Assert.False(dialog.Multiselect);
    });

    [Fact]
    public void Add_UsesThePickedFile_AndCanMoveAndResize() => Run(rig =>
    {
        var s = rig.Open().SourcePanel;
        s.ToggleAdd.Execute(null);
        AddImage(s, null);
        Assert.True(s.IsEmpty);
        Assert.True(s.IsAdding);

        AddImage(s, Png());
        Assert.False(s.IsAdding);
        Assert.True(s.IsImage);
        Assert.Equal("logo.png", s.Selected!.Label);
        Assert.False(s.HasLayerNote);

        var layer = rig.Service.Layers.Selected!;
        s.Placement[0].Value = 30;
        s.Placement[2].Value = 40;
        Assert.Equal(0.3f, layer.X, 2);
        Assert.Equal(0.4f, layer.Width, 2);
    });

    [Fact]
    public void Image_ComesBackAfterRestart_AndAMissingFileCanBeReplaced() => Run(rig =>
    {
        ConfigurationService.Save(new StreamPreferences { FirstRunCompleted = true });
        var path = Png();
        var vm = rig.Open(app: true);
        AddImage(vm.SourcePanel, path);
        vm.SourcePanel.Placement[0].Value = 25;
        Rig.Wait(vm.ShutdownAsync());

        vm = rig.Open(app: true);
        Settle(vm.SourcePanel);
        Assert.True(rig.Service.Layers.Layers.Single().HasImage);
        Assert.Equal(0.25f, rig.Service.Layers.Layers[0].X, 2);
        Rig.Wait(vm.ShutdownAsync());

        File.Delete(path);
        vm = rig.Open(app: true);
        Settle(vm.SourcePanel);
        var s = vm.SourcePanel;
        s.Selected = s.Layers[0];
        Assert.Contains("can't show", s.Layers[0].Label);
        Assert.Contains(LayerImage.MissingIssue, s.LayerNote);

        var w = new MainWindow(vm);
        Layout(w.Root, 864, 600);
        Assert.Equal(Visibility.Visible, w.SourcesEditor.ChooseImageButton.Visibility);

        s.PickImage = () => Png("other.png");
        s.ChooseImage.Execute(null);
        Settle(s);
        Assert.Equal("other.png", s.Layers[0].Label);
        Assert.False(s.HasLayerNote);
        Assert.Equal(0.25f, rig.Service.Layers.Layers[0].X, 2);
        w.Close();
    });

    [Fact]
    public void Image_ShowsInPreview_AndHideEverythingCoversIt() => Run(rig =>
    {
        var vm = rig.Open(capture: true);
        var s = vm.SourcePanel;
        AddImage(s, Png());
        rig.Service.Layers.SetGeometry(rig.Service.Layers.Selected!.Id, 0, 0, 1, 1);

        var idle = new PulseCast.Studio.Controls.LayerOverlay { DataContext = s };
        Layout(idle, 160, 90);
        Assert.Equal(220, Render(idle, 160, 90)[(45 * 160 + 80) * 4 + 2]);

        var w = new MainWindow(vm);
        Rig.Wait(vm.PickScreenAsync());
        Rig.Until(() => rig.Service.Preview.TryGetLatest(out var f, out var fw, out var fh)
            && f[((fh / 2) * fw + fw / 2) * 4 + 2] == 220, () => vm.Status);
        Rig.Until(() => w.Preview.HasFrame);

        vm.HideEverything.Execute(null);
        Assert.False(w.Preview.HasFrame);
        idle.UpdateLayout();
        Assert.Equal(1, idle.IdlePictureCount);
        Assert.DoesNotContain(Render(idle, 160, 90), b => b != 0);
        s.Remove.Execute(null);
        Assert.Equal(0, idle.IdlePictureCount);
        w.Close();
    });
}
