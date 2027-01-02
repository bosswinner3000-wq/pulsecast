using System.ComponentModel;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Threading;
using PulseCast.Studio.Theme;
using PulseCast.Studio.ViewModels;

namespace PulseCast.Studio;

public partial class MainWindow : Window
{
    public MainWindow() : this(new ShellViewModel())
    {
    }

    public MainWindow(ShellViewModel viewModel)
    {
        InitializeComponent();
        var workArea = SystemParameters.WorkArea;
        Width = Math.Max(MinWidth, Math.Min(Width, workArea.Width));
        Height = Math.Max(MinHeight, Math.Min(Height, workArea.Height));
        ViewModel = viewModel;
        DataContext = viewModel;
        if (viewModel.IsLightTheme)
        {
            ThemeManager.Apply(Resources, true);
        }

        viewModel.PropertyChanged += OnViewModelChanged;
        Closed += (_, _) => viewModel.PropertyChanged -= OnViewModelChanged;
    }

    public ShellViewModel ViewModel { get; }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(ShellViewModel.IsLightTheme):
                ThemeManager.Apply(Resources, ViewModel.IsLightTheme);
                break;
            case nameof(ShellViewModel.IsSettingsOpen):
                Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
                    (ViewModel.IsSettingsOpen ? (UIElement)AdvancedToggle : SettingsButton).Focus());
                break;
            case nameof(ShellViewModel.Status):
                Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
                    UIElementAutomationPeer.FromElement(StatusText)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged));
                break;
        }
    }
}
