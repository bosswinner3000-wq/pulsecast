using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace PulseCast.Studio.Controls;

/// <summary>A layout region that screen readers announce as a named group.</summary>
public sealed class Region : ContentControl
{
    public Region()
    {
        Focusable = false;
        IsTabStop = false;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new RegionPeer(this);

    private sealed class RegionPeer(Region owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Group;
        protected override string GetClassNameCore() => nameof(Region);
    }
}

/// <summary>Sizes its child to the largest 16:9 box, or 9:16 when vertical, that fits, centered.</summary>
public sealed class AspectBox : Decorator
{
    public static readonly DependencyProperty IsVerticalProperty = DependencyProperty.Register(nameof(IsVertical), typeof(bool), typeof(AspectBox),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public bool IsVertical
    {
        get => (bool)GetValue(IsVerticalProperty);
        set => SetValue(IsVerticalProperty, value);
    }

    protected override Size MeasureOverride(Size constraint)
    {
        var size = Fit(constraint);
        Child?.Measure(size);
        return size;
    }

    protected override Size ArrangeOverride(Size arrangeSize)
    {
        var size = Fit(arrangeSize);
        Child?.Arrange(new Rect((arrangeSize.Width - size.Width) / 2, (arrangeSize.Height - size.Height) / 2, size.Width, size.Height));
        return arrangeSize;
    }

    private Size Fit(Size available)
    {
        var ratio = IsVertical ? 9.0 / 16.0 : 16.0 / 9.0;
        var width = double.IsInfinity(available.Width) ? 640 : available.Width;
        var height = width / ratio;
        if (height > available.Height)
        {
            height = available.Height;
            width = height * ratio;
        }

        return new Size(width, height);
    }
}
