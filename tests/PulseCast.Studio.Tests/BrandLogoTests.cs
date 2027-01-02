using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PulseCast.Studio.Controls;
using Xunit;

namespace PulseCast.Studio.Tests;

[Collection("WPF")]
public class BrandLogoTests
{
    [Fact]
    public void MainWindow_ShowsLogoAndIcon() => Sta.Run(() =>
    {
        using var rig = new Rig();
        var w = new MainWindow(rig.Open());
        try
        {
            Assert.Same(BrandLogo.WindowIcon, w.Icon);
            var root = (FrameworkElement)w.Content;
            w.ViewModel.IsSettingsOpen = true;
            root.Measure(new Size(864, 600));
            root.Arrange(new Rect(0, 0, 864, 600));
            root.UpdateLayout();
            Assert.Equal(28, w.HeaderLogo.ActualWidth);
            var themeRight = w.ThemeButton.TransformToAncestor(root).Transform(new Point(w.ThemeButton.ActualWidth, 0)).X;
            Assert.True(themeRight > 840, "Header buttons should stay on the right.");
            Assert.Equal(48, w.AboutLogo.ActualWidth);
            Assert.StartsWith("Version ", AboutInfo.VersionText);
            Assert.Contains("Colin Letourneau. All rights reserved.", w.AboutCopyright.Text);
            Assert.Contains("FFmpeg keep their own licenses", w.AboutCopyright.Text);
            // IsVisible is always false in a window that was never shown, so check each ancestor.
            for (DependencyObject? e = w.AboutCopyright; e is not null && e != w; e = VisualTreeHelper.GetParent(e))
            {
                if (e is UIElement element) Assert.Equal(Visibility.Visible, element.Visibility);
            }
            var copyrightRight = w.AboutCopyright.TransformToAncestor(root).Transform(new Point(w.AboutCopyright.ActualWidth, 0)).X;
            Assert.True(w.AboutCopyright.ActualHeight > 0 && copyrightRight <= 864, "The copyright notice should fit in the window.");
        }
        finally { w.Close(); }
    });

    [Theory]
    [InlineData(24)]
    [InlineData(64)]
    public void Logo_DrawsAndHasName(int size) => Sta.Run(() =>
    {
        var logo = new BrandLogo { Width = size, Height = size };
        logo.Measure(new Size(size, size));
        logo.Arrange(new Rect(0, 0, size, size));
        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(logo);
        var pixel = new byte[4];
        bitmap.CopyPixels(new Int32Rect(size / 2, size / 8, 1, 1), pixel, 4, 0);
        Assert.Equal(255, pixel[3]);
        Assert.Equal("PulseCast logo", UIElementAutomationPeer.CreatePeerForElement(logo).GetName());
    });
}
