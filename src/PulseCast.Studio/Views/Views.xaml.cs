using System.ComponentModel;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using PulseCast.Studio.ViewModels;

namespace PulseCast.Studio.Views;

internal static class ViewStyles
{
    // One copy per UI thread, so every view shares the same styles.
    [ThreadStatic] private static ResourceDictionary? _shared;

    public static void Attach(FrameworkElement view)
    {
        _ = System.IO.Packaging.PackUriHelper.UriSchemePack;
        _shared ??= new ResourceDictionary { Source = new Uri("pack://application:,,,/PulseCast.Studio;component/Views/ViewStyles.xaml") };
        view.Resources.MergedDictionaries.Add(_shared);
    }
}

public partial class SourcesView : UserControl
{
    public SourcesView()
    {
        ViewStyles.Attach(this);
        InitializeComponent();
    }

    // The chosen entry disappears, so keep keyboard focus in the panel.
    private void OnAdded(object sender, RoutedEventArgs e) =>
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => AddButton.Focus());

    // The button disappears once the camera works again.
    private void OnRetried(object sender, RoutedEventArgs e) =>
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            ((UIElement?)LayerList.ItemContainerGenerator.ContainerFromItem(LayerList.SelectedItem) ?? LayerList).Focus());
    // Remove turns itself off, so focus moves to Undo.
    private void OnRemoved(object sender, RoutedEventArgs e) =>
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => UndoRemoveButton.Focus());
}

public partial class SoundTimingView : UserControl
{
    public SoundTimingView()
    {
        ViewStyles.Attach(this);
        InitializeComponent();
    }
}

public partial class MixerView : UserControl
{
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(100) };

    public MixerView()
    {
        ViewStyles.Attach(this);
        InitializeComponent();
        _timer.Tick += (_, _) => (DataContext as MixerViewModel)?.Refresh();
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is MixerViewModel old) old.PropertyChanged -= OnMixerChanged;
            if (e.NewValue is MixerViewModel now) now.PropertyChanged += OnMixerChanged;
        };
        Loaded += (_, _) => _timer.Start();
        Unloaded += (_, _) => _timer.Stop();
    }

    private void OnMixerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MixerViewModel.Notice)) KeyNoteView.Announce(NoticeText);
    }

    private void OnMonitorDevicesOpened(object? sender, EventArgs e) => (DataContext as MixerViewModel)?.LoadMonitorDevices();
}

public partial class SetupGuideView : UserControl
{
    private SetupGuideViewModel? _guide;

    public SetupGuideView()
    {
        ViewStyles.Attach(this);
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (_guide is not null) _guide.PropertyChanged -= OnGuideChanged;
            _guide = DataContext as SetupGuideViewModel;
            if (_guide is not null) _guide.PropertyChanged += OnGuideChanged;
        };
        Loaded += (_, _) => { if (_guide?.IsOpen == true) FocusTitle(); };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || e.OriginalSource is ComboBox { IsDropDownOpen: true } or ComboBoxItem) return;
            _guide?.Skip.Execute(null);
            e.Handled = true;
        };
    }

    private void OnGuideChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is "" or null)
        {
            FocusTitle();
        }
        else if (e.PropertyName == nameof(SetupGuideViewModel.IsOpen) && _guide?.IsOpen == false)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                if (Window.GetWindow(this) is not MainWindow window) return;
                var target = window.GoLiveButton.IsEnabled ? (Control)window.GoLiveButton
                    : window.ViewModel.IsStreaming ? window.KeyBox : window.DestinationBox;
                target.Focus();
            });
        }
    }

    private void FocusTitle() => Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
    {
        StepTitle.Focus();
        UIElementAutomationPeer.FromElement(StepTitle)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    });
}
