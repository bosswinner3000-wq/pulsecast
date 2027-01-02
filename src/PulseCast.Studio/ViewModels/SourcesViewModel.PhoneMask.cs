using PulseCast.Studio.Mvvm;

namespace PulseCast.Studio.ViewModels;

/// <summary>Keeps the phone pairing QR code and address off a shared screen while live.</summary>
public sealed partial class SourcesViewModel
{
    private bool _live;
    private bool _phoneRevealed;
    private RelayCommand? _togglePhoneReveal;

    private bool IsPhoneMasked => _live && !_phoneRevealed && Controller.PhoneQrKey is not null;

    public bool CanRevealPhone => _live && Controller.PhoneQrKey is not null;
    public string PhoneRevealLabel => _phoneRevealed ? "Hide QR code" : "Show QR code anyway";

    public RelayCommand TogglePhoneReveal => _togglePhoneReveal ??= new RelayCommand(() =>
    {
        _phoneRevealed = !_phoneRevealed;
        Refresh();
    });

    private string ShownPhoneStatus => IsPhoneMasked
        ? "The QR code and address are hidden while you are live. If you share this screen, viewers could see them and try to connect."
        : _live && _phoneRevealed && Controller.PhoneQrKey is not null
            ? "Viewers may be able to see this now. " + Controller.DescribePhone()
            : Controller.DescribePhone();

    internal void SetLive(bool live)
    {
        if (_live == live) return;
        _live = live;
        _phoneRevealed = false;
        Refresh();
    }
}
