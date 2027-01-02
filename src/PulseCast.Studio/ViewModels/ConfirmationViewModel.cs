using PulseCast.Studio.Mvvm;

namespace PulseCast.Studio.ViewModels;

internal sealed record ConfirmationRequest(string Title, string Message, string KeepLabel, string ConfirmLabel, Action Confirmed);

/// <summary>Asks before a costly action. Tests can answer directly.</summary>
internal interface IConfirmation
{
    void Ask(ConfirmationRequest request);
}

/// <summary>A question shown inside the window. Keeping things as they are is the default.</summary>
public sealed class ConfirmationViewModel : ObservableObject, IConfirmation
{
    private ConfirmationRequest? _request;

    internal ConfirmationViewModel()
    {
        Keep = new RelayCommand(Cancel);
        Confirm = new RelayCommand(() =>
        {
            var confirmed = _request?.Confirmed;
            Show(null);
            confirmed?.Invoke();
        });
    }

    public RelayCommand Keep { get; }
    public RelayCommand Confirm { get; }
    public bool IsOpen => _request is not null;
    public string Title => _request?.Title ?? string.Empty;
    public string Message => _request?.Message ?? string.Empty;
    public string KeepLabel => _request?.KeepLabel ?? "Cancel";
    public string ConfirmLabel => _request?.ConfirmLabel ?? "Continue";

    internal event Action? Changed;

    void IConfirmation.Ask(ConfirmationRequest request) => Show(request);

    internal void Cancel()
    {
        if (_request is not null) Show(null);
    }

    private void Show(ConfirmationRequest? request)
    {
        _request = request;
        Raise(string.Empty);
        Changed?.Invoke();
    }
}
