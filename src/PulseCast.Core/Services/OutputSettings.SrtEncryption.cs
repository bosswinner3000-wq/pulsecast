using PulseCast.App.Models;

namespace PulseCast.App.Services;

internal sealed partial class OutputSettings
{
    // Servers that need an SRT passphrase, kept in step with what was saved.
    private string? _srtEncrypted;
    private string? _alsoSrtEncrypted;
    private bool _srtLoaded;

    private void LoadSrtEncryption()
    {
        if (_srtLoaded) return;
        _srtLoaded = true;
        _srtEncrypted = _loaded.SrtEncryptionRequired ? _loaded.ServerUrl : null;
        _alsoSrtEncrypted = _loaded.AlsoSrtEncryptionRequired ? _loaded.AlsoServerUrl : null;
    }

    private void ApplySrtEncryption(StreamConfig config)
    {
        LoadSrtEncryption();
        config.SrtEncryptionRequired = SrtEncryption.StillRequired(_srtEncrypted, config.ServerUrl);
        config.AlsoSrtEncryptionRequired = SrtEncryption.StillRequired(_alsoSrtEncrypted, config.AlsoServerUrl);
    }

    /// <summary>Call after these settings are saved, so this window enforces what the next launch would.</summary>
    public void RememberSrtEncryption()
    {
        LoadSrtEncryption();
        _srtEncrypted = SrtEncryption.AfterSave(_srtEncrypted, ServerUrl);
        _alsoSrtEncrypted = SrtEncryption.AfterSave(_alsoSrtEncrypted, AlsoServerUrl);
    }

    /// <summary>The user chose to send to this SRT server without encryption.</summary>
    public void StopRequiringSrtEncryption(bool also)
    {
        LoadSrtEncryption();
        if (also) _alsoSrtEncrypted = null;
        else _srtEncrypted = null;
    }
}
