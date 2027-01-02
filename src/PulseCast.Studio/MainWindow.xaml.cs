using System.ComponentModel;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using PulseCast.App.Capture.Wgc;
using PulseCast.App.Services;
using PulseCast.Studio.Theme;
using PulseCast.Studio.ViewModels;

namespace PulseCast.Studio;

public partial class MainWindow : Window
{
    private bool _discoverDevices;
    private bool _shutdownDone;

    public MainWindow()
    {
        InitializeComponent();
        _discoverDevices = true;
        Connect(new ShellViewModel(new StreamService(), CreateHost(this)));
    }

    internal MainWindow(ShellViewModel viewModel)
    {
        InitializeComponent();
        Connect(viewModel);
    }

    public ShellViewModel ViewModel { get; private set; } = null!;

    private static SessionHost CreateHost(MainWindow window) => new()
    {
        Post = action => window.Dispatcher.BeginInvoke(action),
        SaveLayouts = true,
        OpenGuideOnFirstRun = true,
        DeveloperOptions = SessionHost.DeveloperOptionsRequested,
        PickSource = async () =>
        {
            var (selection, item) = await WgcSourcePicker.PickItemAsync(new WindowInteropHelper(window).Handle);
            return new PickedSource(selection, item is null ? null : CaptureSourceChoice.FromItem(item));
        }
    };

    private void Connect(ShellViewModel viewModel)
    {
        var workArea = SystemParameters.WorkArea;
        Width = Math.Max(MinWidth, Math.Min(Width, workArea.Width));
        Height = Math.Max(MinHeight, Math.Min(Height, workArea.Height));

        ViewModel = viewModel;
        KeyBox.Password = viewModel.StreamKey;
        AlsoKeyBox.Password = viewModel.AlsoStreamKey;
        DataContext = viewModel;
        if (viewModel.IsLightTheme)
        {
            ThemeManager.Apply(Resources, true);
        }

        Preview.Attach(viewModel.Preview);
        viewModel.PropertyChanged += OnViewModelChanged;
        AddHandler(LostFocusEvent, new RoutedEventHandler(OnAddressLeft), true);
        AddHandler(LostKeyboardFocusEvent, new RoutedEventHandler(OnAddressLeft), true);
        ConnectAdvanced(viewModel);
        ConnectSafety(viewModel, realApp: _discoverDevices);
        Loaded += OnLoaded;
        Closing += OnClosing;
        Closed += (_, _) =>
        {
            viewModel.PropertyChanged -= OnViewModelChanged;
            Preview.Detach();
            _ = viewModel.ShutdownAsync();
        };
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (!_discoverDevices) return;
        _discoverDevices = false;
        await ViewModel.DiscoverDevicesAsync();
    }

    private async void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_shutdownDone) return;
        e.Cancel = true;
        if (ViewModel.HoldClose()) return;
        await ViewModel.ShutdownAsync();
        if (_shutdownDone) return;
        _shutdownDone = true;
        _ = Dispatcher.BeginInvoke(Close);
    }

    // PasswordBox has no bindable password, so keys pass through here.
    private void OnKeyChanged(object sender, RoutedEventArgs e)
    {
        if (ViewModel is null || _syncingKey) return;
        var box = (PasswordBox)sender;
        if (box == KeyBox) ViewModel.StreamKey = box.Password;
        else ViewModel.AlsoStreamKey = box.Password;
    }

    private void OnAddressLeft(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not TextBox box) return;
        switch (box.GetBindingExpression(TextBox.TextProperty)?.ParentBinding.Path?.Path)
        {
            case nameof(ShellViewModel.ShownServerUrl): ViewModel.SettleServer(StreamKeySlot.Primary); break;
            case nameof(ShellViewModel.ShownAlsoServerUrl): ViewModel.SettleServer(StreamKeySlot.Also); break;
        }
    }

    private bool _syncingKey;

    // A key moved by the view model is not a user edit, so it must not be written back.
    private void SyncKey(PasswordBox box, string key)
    {
        if (box.Password == key) return;
        _syncingKey = true;
        try { box.Password = key; }
        finally { _syncingKey = false; }
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(ShellViewModel.StreamKey):
                SyncKey(KeyBox, ViewModel.StreamKey);
                break;
            case nameof(ShellViewModel.AlsoStreamKey):
                SyncKey(AlsoKeyBox, ViewModel.AlsoStreamKey);
                break;
            case nameof(ShellViewModel.IsVerticalPreview):
                Preview.Attach(ViewModel.Preview);
                break;
            case nameof(ShellViewModel.IsHidden):
                Preview.SetCovered(ViewModel.IsHidden);
                break;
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
