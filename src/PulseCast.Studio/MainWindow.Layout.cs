using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using PulseCast.Studio.Controls;
using PulseCast.Studio.ViewModels;

namespace PulseCast.Studio;

public partial class MainWindow
{
    /// <summary>Below this the header, preview, and sound panel scroll together.</summary>
    internal const double ShortestShellBody = 440;
    private const double TallestMixer = 160;

    static MainWindow() => LiveRegions.Register();

    /// <summary>On small or highly scaled screens the window must fit the work area.</summary>
    internal void FitToWorkArea(Size workArea)
    {
        if (workArea.Width <= 0 || workArea.Height <= 0) return;
        MinWidth = Math.Min(MinWidth, workArea.Width);
        MinHeight = Math.Min(MinHeight, workArea.Height);
        Width = Math.Max(MinWidth, Math.Min(Width, workArea.Width));
        Height = Math.Max(MinHeight, Math.Min(Height, workArea.Height));
    }

    private void ConnectLayout(ShellViewModel viewModel)
    {
        ShellScroll.SizeChanged += (_, e) => FitShell(e.NewSize.Height);
        viewModel.SourcePanel.PropertyChanged += OnSourcesChanged;
        Closed += (_, _) => viewModel.SourcePanel.PropertyChanged -= OnSourcesChanged;
    }

    private void FitShell(double height)
    {
        if (height <= 0) return;
        var scrolls = height < ShortestShellBody;
        ShellScroll.VerticalScrollBarVisibility = scrolls ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        ShellBody.Height = scrolls ? ShortestShellBody : double.NaN;
        MixerScroll.MaxHeight = Math.Clamp(Math.Max(height, ShortestShellBody) * 0.25, 100, TallestMixer);
    }

    private void OnSourcesChanged(object? sender, PropertyChangedEventArgs e)
    {
        var sources = ViewModel.SourcePanel;
        FrameworkElement? opened = e.PropertyName switch
        {
            nameof(SourcesViewModel.IsAdding) when sources.IsAdding => SourcesEditor.AddSection,
            nameof(SourcesViewModel.IsAdjusting) when sources.IsAdjusting => SourcesEditor.AdjustSection,
            _ => null
        };
        if (opened is null) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            opened.UpdateLayout();
            // A section taller than the panel shows its start.
            var height = Math.Min(opened.ActualHeight, SourcesBody.ViewportHeight);
            opened.BringIntoView(new Rect(0, 0, opened.ActualWidth, height));
        });
    }
}
