namespace PulseCast.App.Capture.Phone;

/// <summary>
/// Local Wi-Fi pairing: short code + QR URL for the no-install browser camera page
/// and the PulseCast Remote control page (Milestone 5.4). Same code, same host.
/// The browser camera sends JPEG frames over local HTTPS.
/// </summary>
public sealed class PhonePairingSession
{
    public const string WindowsMobileDevicesSettingsUri = "ms-settings:mobile-devices";

    public const string DefaultIngestHonesty =
        "The Wi-Fi browser camera sends video and microphone sound over local HTTPS once the phone connects. "
        + "Android USB webcam mode and Windows connected camera still work as normal cameras when Windows lists them. "
        + "Phone-as-camera and PulseCast Remote can run together on the same phone. "
        + PulseCastRemote.CombinedHonesty;

    private readonly Func<DateTimeOffset> _utcNow;
    private bool _revoked;
    private readonly object _expiryGate = new();
    private DateTimeOffset _expiresAtUtc;
    private DateTimeOffset? _maxExpiresAtUtc;
    private TimeSpan _idleLimit;

    private PhonePairingSession(
        string pairingCode,
        string pairingUrl,
        string remoteUrl,
        DateTimeOffset expiresAtUtc,
        Func<DateTimeOffset> utcNow)
    {
        PairingCode = pairingCode;
        PairingUrl = pairingUrl;
        RemoteUrl = remoteUrl;
        _expiresAtUtc = expiresAtUtc;
        _utcNow = utcNow;
        State = PhonePairingState.ShowingQr;
        StatusLine = "Scan the QR code on your phone — nothing to install.";
        QualityLabel = "Phone · best the phone reports";
        IngestHonestyNote = DefaultIngestHonesty;
    }

    public string PairingCode { get; }
    public string PairingUrl { get; }
    public string RemoteUrl { get; }
    public string QrPayload => PairingUrl;
    public string RemoteQrPayload => RemoteUrl;
    public DateTimeOffset ExpiresAtUtc
    {
        get { lock (_expiryGate) return _expiresAtUtc; }
    }

    /// <summary>Hard end of a session that use extends, or null for a fixed lifetime.</summary>
    internal DateTimeOffset? MaxExpiresAtUtc => _maxExpiresAtUtc;
    public bool IsRevoked => _revoked;
    public bool IsExpired => _utcNow() >= ExpiresAtUtc;
    public bool IsActive => !_revoked && !IsExpired;
    public PhonePairingState State { get; private set; }
    public string StatusLine { get; private set; }
    public string? ConnectedPhoneLabel { get; private set; }
    public string SourceDisplayName => "Your phone";
    public string QualityLabel { get; private set; }
    public bool WebRtcIngestLive { get; private set; }
    public string IngestHonestyNote { get; private set; }

    public static PhonePairingSession Start(
        string lanHost,
        int port,
        Func<string>? codeFactory = null,
        TimeSpan? lifetime = null,
        Func<DateTimeOffset>? utcNow = null,
        bool useHttps = false)
    {
        if (string.IsNullOrWhiteSpace(lanHost))
        {
            throw new ArgumentException("LAN host is required for pairing.", nameof(lanHost));
        }

        if (port is < 1 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(port), port, "Port must be 1–65535.");
        }

        var clock = utcNow ?? (() => DateTimeOffset.UtcNow);
        var code = PairingSecrets.Normalize(codeFactory?.Invoke() ?? GeneratePairingCode());
        if (code.Length < 4)
        {
            throw new InvalidOperationException("Pairing code must be at least 4 characters.");
        }

        var host = lanHost.Trim();
        var escaped = Uri.EscapeDataString(code);
        var scheme = useHttps ? "https" : "http";
        var phoneUrl = $"{scheme}://{host}:{port}/phone?code={escaped}";
        var remoteUrl = $"{scheme}://{host}:{port}/remote?code={escaped}";
        var ttl = lifetime ?? PairingSecrets.DefaultLifetime;
        return new PhonePairingSession(code, phoneUrl, remoteUrl, clock() + ttl, clock);
    }

    /// <summary>Lets authenticated use push expiry out by <paramref name="idle"/>, never past <paramref name="max"/> from now.</summary>
    internal void ExtendWhileUsed(TimeSpan idle, TimeSpan max)
    {
        lock (_expiryGate)
        {
            _idleLimit = idle;
            _maxExpiresAtUtc = _utcNow() + max;
        }
    }

    /// <summary>Call only after a valid code. Never revives an ended session.</summary>
    internal void NoteUse()
    {
        lock (_expiryGate)
        {
            var now = _utcNow();
            if (_maxExpiresAtUtc is not { } max || _revoked || now >= _expiresAtUtc) return;
            var next = now + _idleLimit;
            if (next > max) next = max;
            if (next > _expiresAtUtc) _expiresAtUtc = next;
        }
    }

    public void Revoke()
    {
        _revoked = true;
        State = PhonePairingState.Idle;
        StatusLine = "Remote pairing stopped.";
    }

    public bool Matches(string? presented) =>
        IsActive && PairingSecrets.CodesEqual(presented, PairingCode);

    public void MarkBrowserConnected(string phoneLabel, string? reportedQuality = null)
    {
        ConnectedPhoneLabel = string.IsNullOrWhiteSpace(phoneLabel) ? "Phone browser" : phoneLabel.Trim();
        State = PhonePairingState.Connected;
        StatusLine =
            $"{ConnectedPhoneLabel} opened the pairing page — Your phone stays a placeholder until frames arrive.";
        QualityLabel = string.IsNullOrWhiteSpace(reportedQuality)
            ? "Phone · best the phone reports"
            : reportedQuality.Trim();
        WebRtcIngestLive = false;
        IngestHonestyNote = DefaultIngestHonesty;
    }

    internal void MarkFramesArriving()
    {
        State = PhonePairingState.Connected;
        StatusLine = "Your phone is sending video.";
    }

    internal void MarkWaiting()
    {
        State = PhonePairingState.ShowingQr;
        ConnectedPhoneLabel = null;
        StatusLine = "Waiting for a phone.";
    }

    public void MarkWifiDropped()
    {
        if (State is PhonePairingState.Idle or PhonePairingState.ShowingQr)
        {
            return;
        }

        State = PhonePairingState.Reconnecting;
        StatusLine = "Reconnecting";
    }

    public static string GeneratePairingCode() => PairingSecrets.GenerateCode();
}
