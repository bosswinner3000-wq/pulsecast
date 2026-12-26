using PulseCast.App.Capture.Camera;

namespace PulseCast.App.Capture.Phone;

/// <summary>
/// Basic settings Use my phone: if a phone is already plugged or linked, select it;
/// otherwise report that Wi-Fi browser pairing is not wired yet. Does not implement remote control (5.4).
/// </summary>
public static class PhoneUseMyPhoneFlow
{
    public sealed record Result(
        PhoneUseMyPhoneOutcome Outcome,
        CameraDeviceInfo? Device,
        PhonePairingSession? Pairing);

    public static Result Resolve(CameraDeviceHub hub, PhonePairingSession? pairing)
    {
        ArgumentNullException.ThrowIfNull(hub);

        var existing = hub.OfKind(CameraDeviceKind.Phone).FirstOrDefault();
        if (existing is not null)
        {
            return new Result(PhoneUseMyPhoneOutcome.SelectedExistingDevice, existing, Pairing: null);
        }

        var session = pairing ?? PhonePairingSession.Start(
            lanHost: "127.0.0.1",
            port: 8787);
        return new Result(PhoneUseMyPhoneOutcome.ShowBrowserPairing, Device: null, session);
    }
}
