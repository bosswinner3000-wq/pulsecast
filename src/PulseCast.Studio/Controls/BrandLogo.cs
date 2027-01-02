using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;
using PulseCast.App.Branding;

namespace PulseCast.Studio.Controls;

/// <summary>
/// The PulseCast logo mark, drawn as vectors from <c>assets/brand</c>. Use it in any WPF view:
/// <c>&lt;c:BrandLogo Width="32" Height="32" /&gt;</c>. The same artwork works on both themes.
/// </summary>
public sealed class BrandLogo : FrameworkElement
{
    private static readonly Lazy<DrawingGroup> Full = new(() => Load(BrandAssets.MarkSvg));
    private static readonly Lazy<DrawingGroup> Small = new(() => Load(BrandAssets.SmallMarkSvg));
    private static readonly Lazy<ImageSource> Icon = new(LoadIcon);

    public BrandLogo()
    {
        Focusable = false;
        AutomationProperties.SetName(this, "PulseCast logo");
    }

    /// <summary>Icon for the title bar and taskbar of any PulseCast window.</summary>
    public static ImageSource WindowIcon => Icon.Value;

    protected override Size MeasureOverride(Size availableSize)
    {
        var side = Math.Min(availableSize.Width, availableSize.Height);
        if (double.IsInfinity(side) || (double.IsNaN(Width) && double.IsNaN(Height)))
        {
            side = Math.Min(side, 32);
        }

        return new Size(side, side);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        var side = Math.Min(ActualWidth, ActualHeight);
        if (side <= 0)
        {
            return;
        }

        drawingContext.PushTransform(new TranslateTransform((ActualWidth - side) / 2, (ActualHeight - side) / 2));
        drawingContext.PushTransform(new ScaleTransform(side / 64, side / 64));
        drawingContext.DrawDrawing(side <= 32 ? Small.Value : Full.Value);
        drawingContext.Pop();
        drawingContext.Pop();
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new LogoPeer(this);

    private static DrawingGroup Load(string name)
    {
        using var stream = new MemoryStream(BrandAssets.Read(name));
        var group = new DrawingGroup();
        foreach (var path in XDocument.Load(stream).Root!.Elements().Where(e => e.Name.LocalName == "path"))
        {
            var rule = (string?)path.Attribute("fill-rule") == "evenodd" ? "F0 " : "F1 ";
            var color = (Color)ColorConverter.ConvertFromString((string)path.Attribute("fill")!);
            group.Children.Add(new GeometryDrawing(new SolidColorBrush(color), null, Geometry.Parse(rule + (string?)path.Attribute("d"))));
        }

        group.Freeze();
        return group;
    }

    private static ImageSource LoadIcon()
    {
        using var stream = new MemoryStream(BrandAssets.Read(BrandAssets.Icon));
        var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
        frame.Freeze();
        return frame;
    }

    private sealed class LogoPeer(BrandLogo owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Image;
        protected override string GetClassNameCore() => nameof(BrandLogo);
    }
}

/// <summary>Text for an About view.</summary>
public static class AboutInfo
{
    public static string VersionText { get; } =
        "Version " + (typeof(AboutInfo).Assembly.GetName().Version?.ToString(3) ?? "unknown");

    public static string CopyrightText { get; } =
        "Copyright © 2026-2027 Colin Letourneau. All rights reserved. " +
        "This covers Colin Letourneau's own PulseCast code. Unauthorized copying is prohibited. " +
        "Open-source components such as FFmpeg keep their own licenses.";
}
