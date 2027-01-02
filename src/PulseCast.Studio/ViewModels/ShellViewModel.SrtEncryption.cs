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
        _settings.DropSrtEncryptionWithUndo(also);
        Edited(also ? nameof(AlsoNeedsSrtPassphrase) : nameof(NeedsSrtPassphrase));
        SaveSettings();
    }

    private string? SaveOutputSettings()
    {
        _settings.RememberSrtEncryption();
        var problem = _preferences.SaveSettings(BuildConfig(), IsAdvancedOpen);
        // Saving can make a server require encryption on the other output.
        if (SrtEncryption.HasPassphrase(ServerUrl) || SrtEncryption.HasPassphrase(AlsoServerUrl)) RefreshReadiness();
        return problem;
    }

    private void RefreshSrtEncryption()
    {
        var config = _settings.BuildConfig();
        // The choice is hidden when the other output encrypts to the same server.
        var main = SrtEncryption.Blocks(config.Destination, config.ServerUrl, config.SrtEncryptionRequired)
                   && !SrtEncryption.EncryptedElsewhere(config.ServerUrl, config.AlsoSendTo, config.AlsoServerUrl);
        var alsoBlocked = SrtEncryption.Blocks(config.AlsoSendTo, config.AlsoServerUrl, config.AlsoSrtEncryptionRequired);
        var also = alsoBlocked
                   && !SrtEncryption.EncryptedElsewhere(config.AlsoServerUrl, config.Destination, config.ServerUrl);
        if (main != NeedsSrtPassphrase || also != AlsoNeedsSrtPassphrase || alsoBlocked != ShowsAlsoPassphraseLink)
        {
            NeedsSrtPassphrase = main;
            AlsoNeedsSrtPassphrase = also;
            ShowsAlsoPassphraseLink = alsoBlocked;
            RaiseAll(nameof(NeedsSrtPassphrase), nameof(AlsoNeedsSrtPassphrase), nameof(ShowsAlsoPassphraseLink));
        }

        RefreshSrtFields();
    }
}
