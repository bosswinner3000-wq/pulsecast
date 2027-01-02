using System.ComponentModel;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Threading;
using PulseCast.Studio.ViewModels;

namespace PulseCast.Studio.Views;

public partial class KeyNoteView : UserControl
{
    private KeyNoteViewModel? _model;

    public KeyNoteView()
    {
        ViewStyles.Attach(this);
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (_model is not null) _model.PropertyChanged -= OnChanged;
            _model = DataContext as KeyNoteViewModel;
            if (_model is not null) _model.PropertyChanged += OnChanged;
        };
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(KeyNoteViewModel.Note)) Announce(NoteText);
        if (e.PropertyName != nameof(KeyNoteViewModel.IsAsking) || _model is null) return;
        if (_model.IsAsking)
        {
            // The safe answer takes focus.
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                KeepButton.Focus();
                QuestionCard.BringIntoView();
            });
            Announce(QuestionText);
        }
        else if (IsKeyboardFocusWithin && Parent is Panel panel)
        {
            panel.Children.OfType<CheckBox>().FirstOrDefault()?.Focus();
        }
    }

    internal static void Announce(UIElement element) =>
        element.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
            UIElementAutomationPeer.FromElement(element)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged));
}
