using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using PulseCast.App.Services;
using PulseCast.Studio.ViewModels;

namespace PulseCast.Studio;

internal static class WpfHotkeys
{
    /// <summary>HotkeyKey uses virtual-key codes, which differ from WPF Key values.</summary>
    public static HotkeyChord Translate(Key key, Key systemKey, ModifierKeys modifiers)
    {
        // F10 and Alt combinations arrive as Key.System.
        var actual = key == Key.System ? systemKey : key;
        var mods = HotkeyKey.None;
        if (modifiers.HasFlag(ModifierKeys.Control)) mods |= HotkeyKey.Control;
        if (modifiers.HasFlag(ModifierKeys.Shift)) mods |= HotkeyKey.Shift;
        if (modifiers.HasFlag(ModifierKeys.Alt)) mods |= HotkeyKey.Alt;
        return new HotkeyChord((HotkeyKey)KeyInterop.VirtualKeyFromKey(actual), mods);
    }

    /// <summary>Plain keys move through a focused list or slider, so they are not shortcuts there.</summary>
    public static bool IsPickerNavigation(HotkeyChord chord, object? target)
    {
        if (chord.Modifiers != HotkeyKey.None || (int)chord.Key is >= 0x70 and <= 0x87) return false;
        for (var node = target as DependencyObject; node is not null;
             node = node is Visual ? VisualTreeHelper.GetParent(node) ?? LogicalTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node))
        {
            if (node is Selector or ComboBoxItem or ListBoxItem or Slider) return true;
        }

        return false;
    }

    public static bool IsTypingTarget(object? target)
    {
        for (var node = target as DependencyObject; node is not null;
             node = node is Visual ? VisualTreeHelper.GetParent(node) ?? LogicalTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node))
        {
            if (node is TextBoxBase or PasswordBox or ComboBox { IsEditable: true }) return true;
        }

        return false;
    }
}

public partial class MainWindow
{
    private bool _wasRemoteOpen;
    private bool _wasLicensesOpen;

    internal MainWindow(StreamService service, QuietUpdater? updater)
    {
        InitializeComponent();
        _discoverDevices = true;
        var host = CreateHost(this);
        Connect(new ShellViewModel(service, new SessionHost
        {
            Post = host.Post,
            PickSource = host.PickSource,
            SaveLayouts = host.SaveLayouts,
            OpenGuideOnFirstRun = host.OpenGuideOnFirstRun,
            DeveloperOptions = host.DeveloperOptions,
            Advanced = new AdvancedHost { Updater = updater }
        }));
    }

    private void ConnectAdvanced(ShellViewModel viewModel)
    {
        PreviewKeyDown += OnHotkey;
        AdvancedHost.LostKeyboardFocus += (_, _) => viewModel.Advanced.Commit();
        AdvancedHost.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) viewModel.Advanced.Commit();
        };
        viewModel.PropertyChanged += OnOverlayChanged;
        Closed += (_, _) => viewModel.PropertyChanged -= OnOverlayChanged;
        viewModel.Maintenance.CloseRequested += Close;
        var remoteClock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        remoteClock.Tick += (_, _) => viewModel.Remote.Refresh();
        remoteClock.Start();
        Closed += (_, _) => remoteClock.Stop();
        _ = viewModel.Maintenance.CheckForUpdatesAsync();
    }

    private void OnHotkey(object sender, KeyEventArgs e)
    {
        var modifiers = Keyboard.Modifiers;
        if (modifiers.HasFlag(ModifierKeys.Windows)) return;
        var chord = WpfHotkeys.Translate(e.Key, e.SystemKey, modifiers);
        if (HandleHotkey(chord, e.OriginalSource, e.IsRepeat)) e.Handled = true;
    }

    internal bool HandleHotkey(HotkeyChord chord, object? target, bool repeat = false)
    {
        if (WpfHotkeys.IsTypingTarget(target) || WpfHotkeys.IsPickerNavigation(chord, target)) return false;
        // Holding a key must not toggle mute or cycle layouts over and over.
        return !repeat && ViewModel.TryHotkey(chord.Key, chord.Modifiers);
    }

    private void OnOverlayChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ShellViewModel.IsOverlayOpen)) return;
        var (remote, licenses) = (ViewModel.IsRemoteOpen, ViewModel.IsLicensesOpen);
        var (wasRemote, wasLicenses) = (_wasRemoteOpen, _wasLicensesOpen);
        (_wasRemoteOpen, _wasLicensesOpen) = (remote, licenses);
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (remote) FocusPart(RemoteHost, "ToggleButton");
            else if (licenses) FocusPart(LicensesHost, "ComponentBox");
            else if (wasRemote) RemoteButton.Focus();
            else if (wasLicenses) FocusPart(AboutToolsHost, "LicensesButton");
        });
    }

    private static void FocusPart(ContentControl host, string name) => Part<UIElement>(host, name)?.Focus();

    internal static T? Part<T>(ContentControl host, string name) where T : class
    {
        host.ApplyTemplate();
        host.UpdateLayout();
        return VisualTreeHelper.GetChildrenCount(host) > 0 && VisualTreeHelper.GetChild(host, 0) is ContentPresenter presenter
            ? host.ContentTemplate.FindName(name, presenter) as T
            : null;
    }
}
