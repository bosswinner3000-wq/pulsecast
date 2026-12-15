namespace PulseCast.App.Capture.Phone;

/// <summary>Browser / Wi-Fi pairing lifecycle for Milestone 3.3 (not remote control).</summary>
public enum PhonePairingState
{
    Idle,
    ShowingQr,
    Connected,
    Reconnecting
}
