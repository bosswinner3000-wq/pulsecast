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

/// <summary>Sizes its child to the largest 16:9 box that fits, centered.</summary>
public sealed class AspectBox : Decorator
{
    private const double Ratio = 16.0 / 9.0;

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

    private static Size Fit(Size available)
    {
        var width = double.IsInfinity(available.Width) ? 640 : available.Width;
        var height = width / Ratio;
        if (height > available.Height)
        {
            height = available.Height;
            width = height * Ratio;
        }

        return new Size(width, height);
    }
}
