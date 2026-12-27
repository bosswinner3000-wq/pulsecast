namespace PulseCast.App.Capture.Phone;

/// <summary>Milestone 5.4 platform honesty for PulseCast Remote.</summary>
public static class PulseCastRemote
{
    public const string NativeAppHonesty =
        "A native PulseCast Remote store app is a separate product per store — this build ships the "
        + "local-network control page that pairs with a pairing code and local URL.";

    public const string BrowserCameraHonesty =
        "The Milestone 3.3 browser page stays the no-install phone-as-camera path; remote control is a "
        + "separate /remote page that can run on the same phone at the same time.";

    public const string LocalNetworkHonesty =
        "PulseCast Remote works on the local network only — same Wi-Fi as the PC, no third-party cloud.";

    public const string CombinedHonesty =
        NativeAppHonesty + " " + BrowserCameraHonesty + " " + LocalNetworkHonesty;
}
