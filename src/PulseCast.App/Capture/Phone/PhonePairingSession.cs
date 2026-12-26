namespace PulseCast.App.Capture.Phone;

/// <summary>
/// Local Wi-Fi pairing: short code + QR URL for the no-install browser page.
/// WebRTC ingest remains honest/partial until a live soak proves frames.
/// </summary>
public sealed class PhonePairingSession
{
    public const string WindowsMobileDevicesSettingsUri = "ms-settings:mobile-devices";

    public const string DefaultIngestHonesty =
        "Browser pairing page and reconnect copy are live; WebRTC phone-frame ingest is partial "
        + "until a trusted local HTTPS soak proves the feed on hardware. "
        + "Android USB webcam mode and Windows connected camera still work as normal cameras when Windows lists them. "
        + "Remote control is Milestone 5.4 — not this path.";

    private PhonePairingSession(string pairingCode, string pairingUrl)
    {
        PairingCode = pairingCode;
        PairingUrl = pairingUrl;
        State = PhonePairingState.ShowingQr;
        StatusLine = "Scan the QR code on your phone — nothing to install.";
        QualityLabel = "Phone · best the phone reports";
        IngestHonestyNote = DefaultIngestHonesty;
    }

    public string PairingCode { get; }
    public string PairingUrl { get; }
    public string QrPayload => PairingUrl;
    public PhonePairingState State { get; private set; }
    public string StatusLine { get; private set; }
    public string? ConnectedPhoneLabel { get; private set; }
    public string SourceDisplayName => "Your phone";
    public string QualityLabel { get; private set; }
    public bool WebRtcIngestLive { get; private set; }
    public string IngestHonestyNote { get; private set; }

    public static PhonePairingSession Start(string lanHost, int port, Func<string>? codeFactory = null)
    {
        if (string.IsNullOrWhiteSpace(lanHost))
        {
            throw new ArgumentException("LAN host is required for pairing.", nameof(lanHost));
        }

        if (port is < 1 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(port), port, "Port must be 1–65535.");
        }

        var code = (codeFactory?.Invoke() ?? GeneratePairingCode()).Trim().ToUpperInvariant();
        if (code.Length < 4)
        {
            throw new InvalidOperationException("Pairing code must be at least 4 characters.");
        }

        var url = $"https://{lanHost.Trim()}:{port}/phone?code={Uri.EscapeDataString(code)}";
        return new PhonePairingSession(code, url);
    }

    public void MarkBrowserConnected(string phoneLabel, string? reportedQuality = null)
    {
        ConnectedPhoneLabel = string.IsNullOrWhiteSpace(phoneLabel) ? "Phone browser" : phoneLabel.Trim();
        State = PhonePairingState.Connected;
        StatusLine =
            $"{ConnectedPhoneLabel} opened the pairing page — Your phone stays a placeholder until frames arrive.";
        QualityLabel = string.IsNullOrWhiteSpace(reportedQuality)
            ? "Phone · best the phone reports"
            : reportedQuality.Trim();
        // Honest: page + session are live; MediaStream/WebRTC ingest not claimed yet.
        WebRtcIngestLive = false;
        IngestHonestyNote = DefaultIngestHonesty;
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

    public static string GeneratePairingCode()
    {
        const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        Span<char> chars = stackalloc char[6];
        for (var i = 0; i < chars.Length; i++)
        {
            chars[i] = alphabet[Random.Shared.Next(alphabet.Length)];
        }

        return new string(chars);
    }
}
