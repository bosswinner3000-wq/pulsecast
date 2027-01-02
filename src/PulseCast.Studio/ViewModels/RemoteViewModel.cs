using System.Globalization;
using PulseCast.App.Capture.Phone;
using PulseCast.Studio.Mvvm;

namespace PulseCast.Studio.ViewModels;

/// <summary>Opt-in phone remote. The address holds the pairing code, so it is never logged.</summary>
public sealed class RemoteViewModel : ObservableObject
{
    internal const string StartFailed = "Remote control could not start. Another app may be using its network connection. Close that app or restart your PC, then try again.";
    internal const string ExpiredMessage = "Remote control expired. Turn it on again to get a new address.";
    internal const string Masked = "••••••";

    private readonly RemoteHost _host;
    private readonly Action<string> _notify;
    private readonly Func<string, bool> _copy;
    private string _message = string.Empty;
    private bool _expired;
    private bool _live;
    private bool _revealed;
    private string _shownExpiry = string.Empty;
    private string? _qrKey;

    internal RemoteViewModel(RemoteHost host, Action<string> notify, Func<string, bool> copy)
    {
        _host = host;
        _notify = notify;
        _copy = copy;
        Toggle = new RelayCommand(ToggleRemote);
        CopyAddress = new RelayCommand(Copy, () => IsOn);
        ToggleReveal = new RelayCommand(() => SetRevealed(!_revealed));
    }

    public RelayCommand Toggle { get; }
    public RelayCommand CopyAddress { get; }
    public RelayCommand ToggleReveal { get; }

    internal RemoteHost Host => _host;

    public bool IsOn => _host.Server is { IsRunning: true } && _host.Pairing is not null;
    public string ToggleLabel => IsOn ? "Turn off remote" : "Turn on remote";
    public string HeaderLabel => IsOn ? "Remote on" : _expired ? "Remote expired" : "Remote";

    // While live, the screen may be shared, so the code and address stay masked until asked for.
    public bool CanReveal => IsOn && _live;
    private bool IsMasked => _live && !_revealed;
    public string RevealLabel => _revealed ? "Hide address and code" : "Show anyway";
    public string MaskNote => !CanReveal ? string.Empty
        : _revealed ? "Viewers may be able to see your address and code now."
        : "Hidden while you are streaming or recording. If you share this screen, viewers could see them and try to control PulseCast. Next time, connect your phone before you start.";

    public System.Windows.Media.ImageSource? Qr { get; private set; }
    public bool HasQr => Qr is not null;

    public string Address => !IsOn ? string.Empty : IsMasked ? "Hidden while live" : _host.Pairing!.RemoteUrl;
    public string Code => !IsOn ? string.Empty : IsMasked ? Masked : _host.Pairing!.PairingCode;
    public string Expiry => IsOn
        ? $"This address works until {Time(_host.Pairing!.ExpiresAtUtc)}. Each use adds {PairingSecrets.DefaultLifetime.TotalMinutes:0} minutes, up to {Time(_host.Pairing.MaxExpiresAtUtc ?? _host.Pairing.ExpiresAtUtc)}. To get a new one, turn remote off and on again."
        : string.Empty;
    public string Message => _message;

    private static string Time(DateTimeOffset at) => at.ToLocalTime().ToString("t", CultureInfo.CurrentCulture);

    internal void ToggleRemote()
    {
        var wasOn = IsOn;
        Refresh();
        if (wasOn && !IsOn) return;
        _host.Toggle();
        _expired = _revealed = false;
        _message = wasOn || IsOn ? string.Empty : _host.NoLocalNetwork ? RemoteHost.NoNetworkMessage : StartFailed;
        if (IsOn != wasOn) _notify(IsOn ? "Remote control is on." : "Remote control is off.");
        RaiseState();
    }

    /// <summary>Keeps the shown expiry current and turns remote off once it has expired. Call on the UI thread.</summary>
    internal void Refresh()
    {
        if (!IsOn) return;
        if (!_host.Pairing!.IsActive)
        {
            _host.Stop();
            _expired = true;
            _revealed = false;
            _message = ExpiredMessage;
            _notify(ExpiredMessage);
            RaiseState();
        }
        else if (Expiry != _shownExpiry)
        {
            _shownExpiry = Expiry;
            Raise(nameof(Expiry));
        }
    }

    internal void SetLive(bool live)
    {
        if (_live == live) return;
        _live = live;
        _revealed = false;
        RaiseState();
    }

    internal void HideAgain()
    {
        if (_revealed) SetRevealed(false);
    }

    private void SetRevealed(bool revealed)
    {
        _revealed = revealed;
        RaiseState();
    }

    private void RaiseState()
    {
        _shownExpiry = Expiry;
        var key = IsOn && !IsMasked ? _host.Pairing!.RemoteQrPayload : null;
        if (key != _qrKey)
        {
            _qrKey = key;
            Qr = key is null ? null : SourcesViewModel.QrImage(PhoneCameraHost.RenderQr(key));
        }

        foreach (var name in new[] { nameof(Qr), nameof(HasQr), nameof(IsOn), nameof(ToggleLabel), nameof(HeaderLabel), nameof(Address), nameof(Code), nameof(Expiry), nameof(Message), nameof(CanReveal), nameof(RevealLabel), nameof(MaskNote) })
        {
            Raise(name);
        }

        CopyAddress.RaiseCanExecuteChanged();
    }

    private void Copy()
    {
        if (!IsOn) return;
        _message = _copy(_host.Pairing!.RemoteUrl) ? "Address copied."
            : IsMasked ? "Could not copy the address. Try again, or show it and copy it yourself."
            : "Could not copy the address. Select it and copy it yourself.";
        Raise(nameof(Message));
    }

    internal void Stop() => _host.Stop();
}
