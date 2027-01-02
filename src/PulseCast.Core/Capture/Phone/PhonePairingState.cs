namespace PulseCast.App.Capture.Phone;

/// <summary>Browser / Wi-Fi pairing lifecycle for Milestone 3.3 camera and 5.4 remote.</summary>
public enum PhonePairingState
{
    Idle,
    ShowingQr,
    Connected,
    Reconnecting
}
