using System.Globalization;
using PulseCast.App.Capture.Phone;
using PulseCast.Studio.Mvvm;

namespace PulseCast.Studio.ViewModels;

/// <summary>Opt-in phone remote. The address holds the pairing code, so it is never logged.</summary>
public sealed class RemoteViewModel : ObservableObject
{
    internal const string StartFailed = "Remote control could not start. Close any other copy of PulseCast and try again.";

    private readonly RemoteHost _host;
    private readonly Action<string> _notify;
    private readonly Func<string, bool> _copy;
    private string _message = string.Empty;

    internal RemoteViewModel(RemoteHost host, Action<string> notify, Func<string, bool> copy)
    {
        _host = host;
        _notify = notify;
        _copy = copy;
        Toggle = new RelayCommand(ToggleRemote);
        CopyAddress = new RelayCommand(Copy, () => IsOn);
    }

    public RelayCommand Toggle { get; }
    public RelayCommand CopyAddress { get; }

    internal RemoteHost Host => _host;

    public bool IsOn => _host.Server is { IsRunning: true } && _host.Pairing is not null;
    public string ToggleLabel => IsOn ? "Turn off remote" : "Turn on remote";
    public string HeaderLabel => IsOn ? "Remote on" : "Remote";
    public string Address => IsOn ? _host.Pairing!.RemoteUrl : string.Empty;
    public string Code => IsOn ? _host.Pairing!.PairingCode : string.Empty;
    public string Expiry => IsOn
        ? $"This address works until {_host.Pairing!.ExpiresAtUtc.ToLocalTime().ToString("t", CultureInfo.CurrentCulture)}. To get a new one, turn remote off and on again."
        : string.Empty;
    public string Message => _message;

    internal void ToggleRemote()
    {
        var wasOn = IsOn;
        _host.Toggle();
        _message = !wasOn && !IsOn ? StartFailed : string.Empty;
        if (IsOn != wasOn) _notify(IsOn ? "Remote control is on." : "Remote control is off.");
        foreach (var name in new[] { nameof(IsOn), nameof(ToggleLabel), nameof(HeaderLabel), nameof(Address), nameof(Code), nameof(Expiry), nameof(Message) })
        {
            Raise(name);
        }

        CopyAddress.RaiseCanExecuteChanged();
    }

    private void Copy()
    {
        _message = _copy(Address) ? "Address copied." : "Could not copy the address. Select it and copy it yourself.";
        Raise(nameof(Message));
    }

    internal void Stop() => _host.Stop();
}
