using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using PulseCast.Studio.ViewModels;

namespace PulseCast.Studio;

public partial class MainWindow
{
    private IInputElement? _focusBeforeQuestion;

    private void ConnectSafety(ShellViewModel viewModel, bool realApp)
    {
        if (realApp)
        {
            viewModel.StopGuard = TimeSpan.FromSeconds(1.5);
            viewModel.AskBeforeClosing = true;
        }

        viewModel.CloseConfirmed += Close;
        viewModel.Confirmation.Changed += OnQuestionChanged;
        viewModel.PropertyChanged += OnSafetyChanged;
        Closed += (_, _) =>
        {
            viewModel.CloseConfirmed -= Close;
            viewModel.Confirmation.Changed -= OnQuestionChanged;
            viewModel.PropertyChanged -= OnSafetyChanged;
        };
        SyncPassphrases();
    }

    private void OnQuestionChanged()
    {
        if (ViewModel.Confirmation.IsOpen)
        {
            _focusBeforeQuestion ??= Keyboard.FocusedElement;
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () => KeepButton.Focus());
            return;
        }

        var before = _focusBeforeQuestion;
        _focusBeforeQuestion = null;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => before?.Focus());
    }

    private void OnSafetyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(ShellViewModel.SrtPassphrase) or nameof(ShellViewModel.AlsoSrtPassphrase):
                SyncPassphrases();
                break;
            case nameof(ShellViewModel.IsSettingsOpen) when ViewModel.FocusAlsoPassphrase:
                Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
                {
                    AlsoPassphraseBox.BringIntoView();
                    AlsoPassphraseBox.Focus();
                });
                break;
            case nameof(ShellViewModel.IsHidden) when !ViewModel.IsHidden && ShowPreviewButton.IsKeyboardFocused:
                Dispatcher.BeginInvoke(DispatcherPriority.Input, () => HideEverythingButton.Focus());
                break;
        }
    }

    private void SyncPassphrases()
    {
        SyncKey(PassphraseBox, ViewModel.SrtPassphrase);
        SyncKey(AlsoPassphraseBox, ViewModel.AlsoSrtPassphrase);
    }

    private void OnPassphraseChanged(object sender, RoutedEventArgs e)
    {
        if (ViewModel is null || _syncingKey) return;
        var box = (PasswordBox)sender;
        if (box == PassphraseBox) ViewModel.SrtPassphrase = box.Password;
        else ViewModel.AlsoSrtPassphrase = box.Password;
    }

    private void OnSrtDropClicked(object sender, RoutedEventArgs e) =>
        Dispatcher.BeginInvoke(DispatcherPriority.Input,
            () => (sender == SendWithoutEncryptionButton ? UndoSrtDropButton
                : sender == SendAlsoWithoutEncryptionShortcut ? UndoAlsoSrtDropShortcut : UndoAlsoSrtDropButton).Focus());

    private void OnSrtUndoClicked(object sender, RoutedEventArgs e) =>
        Dispatcher.BeginInvoke(DispatcherPriority.Input,
            () => (sender == UndoSrtDropButton ? (UIElement)PassphraseBox
                : sender == UndoAlsoSrtDropShortcut ? OpenAlsoPassphraseButton : AlsoPassphraseBox).Focus());
}
