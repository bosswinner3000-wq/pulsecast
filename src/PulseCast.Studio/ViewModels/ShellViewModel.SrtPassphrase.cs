using PulseCast.App.Services;
using PulseCast.Studio.Mvvm;

namespace PulseCast.Studio.ViewModels;

/// <summary>
/// The masked passphrase boxes. What is typed goes into the in-memory address, so validation,
/// saving, and redaction treat it like a passphrase pasted with the address.
/// </summary>
public sealed partial class ShellViewModel
{
    public const string SrtRequiredText = "This server used encryption before. Enter its passphrase to go live.";
    public const string SrtSharedText = "Your second destination uses encryption on this same server. Enter its passphrase here too, or use a different server.";

    /// <summary>The way to the second passphrase stays open even when encryption can't be dropped.</summary>
    public bool ShowsAlsoPassphraseLink { get; private set; }

    // The address exactly as composed from a masked box. Any other address is shown as it is.
    private string? _maskedUrl;
    private string? _alsoMaskedUrl;
    private string _maskedShown = string.Empty;
    private string _alsoMaskedShown = string.Empty;
    private RelayCommand? _undoDrop;
    private RelayCommand? _undoAlsoDrop;
    private RelayCommand? _openAlsoPassphrase;
    private (bool, bool, bool, bool, bool, bool) _srtShown;

    internal bool FocusAlsoPassphrase { get; set; }

    public bool ShowsSrtPassphrase => OutputSettings.IsSrt(Destination);
    public bool ShowsAlsoSrtPassphrase => OutputSettings.IsSrt(AlsoSendTo);
    public bool CanEnterSrtPassphrase => ShowsSrtPassphrase && OutputSettings.CanHoldSrtPassphrase(ServerUrl);
    public bool CanEnterAlsoSrtPassphrase => ShowsAlsoSrtPassphrase && OutputSettings.CanHoldSrtPassphrase(AlsoServerUrl);

    public bool CanUndoSrtDrop => !NeedsSrtPassphrase && ShowsSrtPassphrase && _settings.CanRequireSrtEncryptionAgain(false);
    public bool CanUndoAlsoSrtDrop => !AlsoNeedsSrtPassphrase && ShowsAlsoSrtPassphrase && _settings.CanRequireSrtEncryptionAgain(true);

    // One Undo on the main panel is enough when both outputs use the same server.
    public bool ShowsAlsoSrtUndoShortcut => !IsRunning && CanUndoAlsoSrtDrop
        && !(CanUndoSrtDrop && OutputSettings.SameSrtServer(ServerUrl, AlsoServerUrl));

    public RelayCommand UndoSrtDrop => _undoDrop ??= new RelayCommand(() => RestoreSrtEncryption(also: false));
    public RelayCommand UndoAlsoSrtDrop => _undoAlsoDrop ??= new RelayCommand(() => RestoreSrtEncryption(also: true));
    public RelayCommand OpenAlsoPassphrase => _openAlsoPassphrase ??= new RelayCommand(() =>
    {
        IsAdvancedOpen = true;
        FocusAlsoPassphrase = true;
        IsSettingsOpen = true;
        FocusAlsoPassphrase = false;
    });

    public string ShownServerUrl
    {
        get => Shown(false);
        set => EditShown(false, value ?? string.Empty);
    }

    public string ShownAlsoServerUrl
    {
        get => Shown(true);
        set => EditShown(true, value ?? string.Empty);
    }

    public string SrtPassphrase
    {
        get => CanEnterSrtPassphrase ? OutputSettings.SrtPassphraseIn(ServerUrl) : string.Empty;
        set => EnterPassphrase(false, value ?? string.Empty);
    }

    public string AlsoSrtPassphrase
    {
        get => CanEnterAlsoSrtPassphrase ? OutputSettings.SrtPassphraseIn(AlsoServerUrl) : string.Empty;
        set => EnterPassphrase(true, value ?? string.Empty);
    }

    private string Address(bool also) => also ? AlsoServerUrl : ServerUrl;

    private bool IsMasked(bool also) => (also ? _alsoMaskedUrl : _maskedUrl) is { } masked && masked == Address(also);

    private string Shown(bool also) => !IsMasked(also) ? Address(also) : also ? _alsoMaskedShown : _maskedShown;

    private void SetAddress(bool also, string url, bool masked, string shown = "")
    {
        if (also) _alsoMaskedShown = shown; else _maskedShown = shown;
        if (also) _alsoMaskedUrl = masked ? url : null;
        else _maskedUrl = masked ? url : null;
        if (also) AlsoServerUrl = url; else ServerUrl = url;
        RaiseSrtFields();
    }

    private void EditShown(bool also, string shown)
    {
        if (shown == Shown(also)) return;
        var current = Address(also);
        // The passphrase stays only while the address points at the same server.
        var keep = IsMasked(also) && OutputSettings.CanHoldSrtPassphrase(shown)
            && OutputSettings.SameSrtServer(current, shown)
            && OutputSettings.SrtPassphraseIn(shown).Length == 0;
        SetAddress(also, keep ? OutputSettings.WithSrtPassphrase(shown, OutputSettings.SrtPassphraseIn(current)) : shown, keep, shown);
    }

    private void EnterPassphrase(bool also, string passphrase)
    {
        if (IsRunning || !(also ? CanEnterAlsoSrtPassphrase : CanEnterSrtPassphrase)) return;
        var current = Address(also);
        if (passphrase == OutputSettings.SrtPassphraseIn(current)) return;
        var shown = IsMasked(also) ? Shown(also) : OutputSettings.WithSrtPassphrase(current, string.Empty);
        SetAddress(also, OutputSettings.WithSrtPassphrase(current, passphrase), passphrase.Length > 0, shown);
    }

    private void RestoreSrtEncryption(bool also)
    {
        if (IsRunning || !(also ? CanUndoAlsoSrtDrop : CanUndoSrtDrop)) return;
        _settings.RequireSrtEncryptionAgain(also);
        Edited(also ? nameof(AlsoNeedsSrtPassphrase) : nameof(NeedsSrtPassphrase));
        SaveSettings();
    }

    private void RaiseSrtFields() => RaiseAll(nameof(ShownServerUrl), nameof(ShownAlsoServerUrl),
        nameof(SrtPassphrase), nameof(AlsoSrtPassphrase), nameof(ShowsSrtPassphrase), nameof(ShowsAlsoSrtPassphrase),
        nameof(CanEnterSrtPassphrase), nameof(CanEnterAlsoSrtPassphrase), nameof(CanUndoSrtDrop), nameof(CanUndoAlsoSrtDrop), nameof(ShowsAlsoSrtUndoShortcut));

    private string _srtAddresses = string.Empty;

    private void RefreshSrtFields()
    {
        var shown = (ShowsSrtPassphrase, ShowsAlsoSrtPassphrase, CanEnterSrtPassphrase, CanEnterAlsoSrtPassphrase, CanUndoSrtDrop, CanUndoAlsoSrtDrop);
        var addresses = ServerUrl + "\n" + AlsoServerUrl;
        if (shown == _srtShown && addresses == _srtAddresses) return;
        (_srtShown, _srtAddresses) = (shown, addresses);
        RaiseSrtFields();
    }
}
