using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace PulseCast.Studio.Controls;

/// <summary>
/// WPF announces a live region only when told it changed. This tells it for every TextBlock
/// with a LiveSetting, so marking one in XAML is enough.
/// </summary>
internal static class LiveRegions
{
    private static readonly DependencyPropertyDescriptor Text =
        DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty, typeof(TextBlock));
    private static readonly DependencyProperty PendingProperty =
        DependencyProperty.RegisterAttached("Pending", typeof(bool), typeof(LiveRegions));
    private static readonly DependencyProperty WatchedProperty =
        DependencyProperty.RegisterAttached("Watched", typeof(bool), typeof(LiveRegions));

    /// <summary>Lets tests see announcements, which otherwise need a screen reader.</summary>
    [ThreadStatic] internal static Action<TextBlock>? Observer;

    internal static void Register()
    {
        AutomationProperties.LiveSettingProperty.OverrideMetadata(typeof(TextBlock),
            new FrameworkPropertyMetadata(AutomationLiveSetting.Off, OnLiveSettingChanged));
    }

    private static void OnLiveSettingChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock block) return;
        var on = (AutomationLiveSetting)e.NewValue != AutomationLiveSetting.Off;
        if (on == (bool)block.GetValue(WatchedProperty)) return;
        block.SetValue(WatchedProperty, on);
        if (on) Text.AddValueChanged(block, OnTextChanged);
        else Text.RemoveValueChanged(block, OnTextChanged);
    }

    private static void OnTextChanged(object? sender, EventArgs e)
    {
        if (sender is not TextBlock block || (bool)block.GetValue(PendingProperty)) return;
        block.SetValue(PendingProperty, true);
        // Wait for the visibility that usually changes with the text.
        block.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            block.SetValue(PendingProperty, false);
            // A focusable region, such as the guide title, is announced when it takes focus.
            if (block.Focusable || string.IsNullOrWhiteSpace(block.Text) || !IsShown(block)) return;
            if (AutomationProperties.GetLiveSetting(block) == AutomationLiveSetting.Off) return;
            Observer?.Invoke(block);
            if (AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
                UIElementAutomationPeer.CreatePeerForElement(block)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        });
    }

    // IsVisible is false until the window is on screen, so walk the tree instead.
    private static bool IsShown(DependencyObject element)
    {
        for (DependencyObject? node = element; node is not null and not Window;
             node = VisualTreeHelper.GetParent(node) ?? LogicalTreeHelper.GetParent(node))
        {
            if (node is UIElement { Visibility: not Visibility.Visible }) return false;
        }

        return true;
    }
}
