using PulseCast.App.Services;
using PulseCast.Studio.Mvvm;

namespace PulseCast.Studio.ViewModels;

/// <summary>Lets the user stop requiring encryption for an SRT server that used it before.</summary>
public sealed partial class ShellViewModel
{
    private RelayCommand? _sendWithoutEncryption;
    private RelayCommand? _sendAlsoWithoutEncryption;

    public bool NeedsSrtPassphrase { get; private set; }
    public bool AlsoNeedsSrtPassphrase { get; private set; }

    public RelayCommand SendWithoutEncryption => _sendWithoutEncryption ??=
        new RelayCommand(() => DropSrtEncryption(also: false));

    public RelayCommand SendAlsoWithoutEncryption => _sendAlsoWithoutEncryption ??=
        new RelayCommand(() => DropSrtEncryption(also: true));

    private void DropSrtEncryption(bool also)
    {
        if (IsRunning || !(also ? AlsoNeedsSrtPassphrase : NeedsSrtPassphrase)) return;
        _settings.StopRequiringSrtEncryption(also);
        if (also) _alsoDroppedFor = AlsoServerUrl; else _droppedFor = ServerUrl;
        Edited(also ? nameof(AlsoNeedsSrtPassphrase) : nameof(NeedsSrtPassphrase));
        SaveSettings();
    }

    private string? SaveOutputSettings()
    {
        _settings.RememberSrtEncryption();
        return _preferences.SaveSettings(BuildConfig(), IsAdvancedOpen);
    }

    private void RefreshSrtEncryption()
    {
        var config = _settings.BuildConfig();
        var main = SrtEncryption.Blocks(config.Destination, config.ServerUrl, config.SrtEncryptionRequired);
        var also = SrtEncryption.Blocks(config.AlsoSendTo, config.AlsoServerUrl, config.AlsoSrtEncryptionRequired);
        if (main != NeedsSrtPassphrase || also != AlsoNeedsSrtPassphrase)
        {
            NeedsSrtPassphrase = main;
            AlsoNeedsSrtPassphrase = also;
            RaiseAll(nameof(NeedsSrtPassphrase), nameof(AlsoNeedsSrtPassphrase));
        }

        RefreshSrtFields();
    }
}
