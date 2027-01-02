using System.Globalization;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using PulseCast.Studio.Controls;
using PulseCast.Studio.Theme;
using PulseCast.Studio.ViewModels;
using Xunit;

namespace PulseCast.Studio.Tests;

[Collection("WPF")]
public class ShellViewModelTests : IDisposable
{
    private readonly Rig _rig = new();
    public void Dispose() { _rig.Dispose(); SynchronizationContext.SetSynchronizationContext(null); }

    [Fact]
    public void Defaults_AreDarkWithPanelsOpenAndAdvancedOff()
    {
        var vm = _rig.Open();
        Assert.False(vm.IsLightTheme);
        Assert.True(vm.IsSourcesOpen);
        Assert.True(vm.IsDestinationOpen);
        Assert.False(vm.IsAdvancedOpen);
        Assert.False(vm.IsStudioModeOn);
        Assert.False(vm.IsReplayOn);
    }

    [Fact]
    public void Commands_ToggleThemePanelsAndSettings()
    {
        var vm = _rig.Open();
        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        vm.ToggleTheme.Execute(null);
        Assert.True(vm.IsLightTheme);
        Assert.Equal("Dark theme", vm.ThemeToggleLabel);
        Assert.Contains(nameof(vm.ThemeToggleLabel), changed);

        vm.ToggleSources.Execute(null);
        Assert.False(vm.IsSourcesOpen);
        Assert.True(vm.IsDestinationOpen);
        Assert.Equal("Expand sources panel", vm.SourcesToggleName);

        vm.ToggleDestination.Execute(null);
        Assert.False(vm.IsDestinationOpen);

        vm.OpenSettings.Execute(null);
        Assert.False(vm.IsShellEnabled);
        vm.CloseSettings.Execute(null);
        Assert.True(vm.IsShellEnabled);
    }

    [Fact]
    public void UnreadyAndUnconnectedCommands_StayOff()
    {
        var vm = _rig.Open();
        Assert.False(vm.GoLive.CanExecute(null));
        Assert.False(vm.OpenRemote.CanExecute(null));
        Assert.False(vm.ShowThisNow.CanExecute(null));
    }
}

[Collection("WPF")]
public class ThemeTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Palette_MatchesAppTheme(bool light)
    {
        var source = File.ReadAllText(FindRepoFile("src/PulseCast.App/UI/AppTheme.cs"));
        var block = Regex.Match(source, (light ? "Light" : "Dark") + @" \{ get; \} = new\((.*?)\);", RegexOptions.Singleline).Groups[1].Value;
        var expected = Regex.Matches(block, @"(\w+): Color\.FromArgb\((\d+), (\d+), (\d+)\)");
        Assert.Equal(14, expected.Count);

        Sta.Run(() =>
        {
            var palette = ThemeManager.LoadPalette(light);
            foreach (Match m in expected)
            {
                byte B(int i) => byte.Parse(m.Groups[i].Value, CultureInfo.InvariantCulture);
                Assert.Equal(Color.FromRgb(B(2), B(3), B(4)), Get(palette, m.Groups[1].Value));
            }
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Palette_MeetsAaContrast(bool light) => Sta.Run(() =>
    {
        var p = ThemeManager.LoadPalette(light);
        void Check(string fg, string bg, double min)
        {
            var ratio = Contrast(Get(p, fg), Get(p, bg));
            Assert.True(ratio >= min, $"{fg} on {bg} is {ratio:F2}:1, needs {min}:1");
        }

        foreach (var bg in new[] { "Background", "Surface", "Elevated", "Input", "Preview" })
        {
            Check("Foreground", bg, 4.5);
            Check("Muted", bg, 4.5);
            Check("Accent", bg, 4.5);
            Check("Border", bg, 3.0);
        }

        Check("AccentText", "Accent", 4.5);
        Check("DangerText", "Danger", 4.5);
        Check("LiveText", "Live", 4.5);
    });

    private static Color Get(ResourceDictionary p, string name) => ((SolidColorBrush)p[name + "Brush"]).Color;

    private static double Contrast(Color a, Color b)
    {
        static double Ch(byte v) { var c = v / 255.0; return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4); }
        static double L(Color c) => 0.2126 * Ch(c.R) + 0.7152 * Ch(c.G) + 0.0722 * Ch(c.B);
        var (x, y) = (L(a), L(b));
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    private static string FindRepoFile(string relative)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, relative);
            if (File.Exists(path)) return path;
        }

        throw new FileNotFoundException(relative);
    }
}

[Collection("WPF")]
public class MainWindowTests
{
    // Client area of an 880x640 window after the frame and title bar.
    private static readonly Size Small = new(864, 600);

    [Fact]
    public void Layout_FitsSmallWindow() => WithWindow(w =>
    {
        Assert.Equal(880, w.MinWidth);
        Assert.Equal(640, w.MinHeight);
        Layout(w);

        var left = Bounds(w, w.SourcesPanel);
        var stage = Bounds(w, w.Stage);
        var right = Bounds(w, w.DestinationPanel);
        var mixer = Bounds(w, w.Mixer);
        var status = Bounds(w, w.StatusText);

        Assert.True(left.Right <= stage.Left && stage.Right <= right.Left);
        Assert.True(stage.Width > left.Width && stage.Width > right.Width);
        Assert.True(mixer.Top >= stage.Bottom && status.Top >= mixer.Bottom);
        Assert.True(status.Bottom <= Small.Height && right.Right <= Small.Width);
        Assert.True(right.Contains(Bounds(w, w.GoLiveButton)));
        Assert.True(stage.Contains(Bounds(w, w.HideEverythingButton)));
        Assert.Equal(16.0 / 9.0, w.PreviewSurface.ActualWidth / w.PreviewSurface.ActualHeight, 1);
    });

    [Fact]
    public void CollapsingPanels_GrowsPreview() => WithWindow(w =>
    {
        Layout(w);
        var before = w.Stage.ActualWidth;
        w.ViewModel.ToggleSources.Execute(null);
        w.ViewModel.ToggleDestination.Execute(null);
        Layout(w);
        Assert.True(w.Stage.ActualWidth > before + 250);
        Assert.Equal(Visibility.Collapsed, w.SourcesBody.Visibility);
        Assert.Equal(Visibility.Collapsed, w.DestinationBody.Visibility);
        Assert.True(w.SourcesToggle.ActualWidth > 0);
    });

    [Fact]
    public void ThemeToggle_SwapsBrushes() => WithWindow(w =>
    {
        Assert.Equal(Color.FromRgb(17, 24, 31), ((SolidColorBrush)w.Background).Color);
        w.ViewModel.ToggleTheme.Execute(null);
        Layout(w);
        Assert.Equal(Color.FromRgb(241, 246, 247), ((SolidColorBrush)w.Background).Color);
        Assert.Equal(Color.FromRgb(255, 255, 255), ((SolidColorBrush)w.SourcesPanel.Background).Color);
    });

    [Fact]
    public void ApprovedLabels_AndAdvancedOnlyControls() => WithWindow(w =>
    {
        Layout(w);
        Assert.Equal("Hide everything", w.HideEverythingButton.Content);
        Assert.Equal("Show this now", w.ShowThisNowButton.Content);
        Assert.Equal(Visibility.Collapsed, w.ShowThisNowButton.Visibility);
        Assert.Equal(Visibility.Collapsed, w.SaveReplayButton.Visibility);
        Assert.Equal(Visibility.Collapsed, w.AdvancedSection.Visibility);

        w.ViewModel.OpenSettings.Execute(null);
        w.ViewModel.IsAdvancedOpen = true;
        w.ViewModel.IsStudioModeOn = true;
        w.ViewModel.IsReplayOn = true;
        Layout(w);
        Assert.Equal(Visibility.Visible, w.AdvancedSection.Visibility);
        Assert.Equal(Visibility.Visible, w.ShowThisNowButton.Visibility);
        Assert.Equal(Visibility.Visible, w.SaveReplayButton.Visibility);
        Assert.False(w.Shell.IsEnabled);
        Assert.True(Bounds(w, w.Stage).Contains(Bounds(w, w.HideEverythingButton)));
    });

    [Fact]
    public void Controls_HaveNamesAndFocusRings() => WithWindow(w =>
    {
        w.ViewModel.IsSettingsOpen = true;
        w.ViewModel.IsAdvancedOpen = true;
        Layout(w);
        var controls = Descendants(w.Root).OfType<Control>()
            .Where(c => c is Button or CheckBox or ComboBox or PasswordBox or TextBox or Slider).ToList();
        Assert.True(controls.Count > 20);
        foreach (var c in controls)
        {
            Assert.False(string.IsNullOrWhiteSpace(UIElementAutomationPeer.CreatePeerForElement(c).GetName()), $"{c.GetType().Name} has no name");
            Assert.Same(w.FindResource("FocusRing"), c.FocusVisualStyle);
        }

        var peer = UIElementAutomationPeer.CreatePeerForElement(w.SourcesPanel);
        Assert.Equal(AutomationControlType.Group, peer.GetAutomationControlType());
        Assert.Equal("Sources", peer.GetName());
        Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(w.StatusText));
        Assert.All(Descendants(w.Root).OfType<Region>(), r => Assert.False(string.IsNullOrEmpty(AutomationProperties.GetName(r))));
    });

    private static void WithWindow(Action<MainWindow> test) => Sta.Run(() =>
    {
        using var rig = new Rig();
        var w = new MainWindow(rig.Open());
        try { test(w); }
        finally { w.Close(); }
    });

    private static void Layout(Window w)
    {
        var root = (FrameworkElement)w.Content;
        for (var i = 0; i < 2; i++)
        {
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
            root.Measure(Small);
            root.Arrange(new Rect(Small));
            root.UpdateLayout();
        }
    }

    private static Rect Bounds(MainWindow w, FrameworkElement e)
        => e.TransformToAncestor(w.Root).TransformBounds(new Rect(e.RenderSize));

    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            yield return child;
            foreach (var d in Descendants(child)) yield return d;
        }
    }
}

internal static class Sta
{
    public static void Run(Action action)
    {
        ExceptionDispatchInfo? error = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { error = ExceptionDispatchInfo.Capture(ex); }
            finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        if (!thread.Join(TimeSpan.FromSeconds(25))) throw new TimeoutException("WPF test timed out.");
        error?.Throw();
    }
}
