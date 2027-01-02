namespace PulseCast.App.Capture.Camera;

/// <summary>Maps Windows-friendly names to webcam / capture card / virtual camera / phone.</summary>
public static class CameraDeviceClassifier
{
    public static CameraDeviceKind Classify(string plainName)
    {
        var name = plainName ?? string.Empty;
        if (ContainsAny(name, "virtual", "obs virtual", "manycam", "snap camera", "mmhmm"))
        {
            return CameraDeviceKind.VirtualCamera;
        }

        // Milestone 3.3: USB Android webcam mode + Windows connected / Phone Link cameras.
        if (ContainsAny(
                name,
                "android webcam",
                "phone link",
                "link to windows",
                "connected camera",
                "continuity camera")
            || (ContainsAny(name, "pixel", "galaxy", "samsung")
                && ContainsAny(name, "webcam", "phone", "camera"))
            || (ContainsAny(name, "android") && ContainsAny(name, "webcam", "uvc")))
        {
            return CameraDeviceKind.Phone;
        }

        // Elgato's Facecam line is webcams.
        if (IsFacecam(name))
        {
            return CameraDeviceKind.Webcam;
        }

        if (ContainsAny(
                name,
                "elgato",
                "avermedia",
                "capture",
                "cam link",
                "live gamer",
                "hd60",
                "4k60",
                "game capture",
                "hdmi"))
        {
            return CameraDeviceKind.CaptureCard;
        }

        return CameraDeviceKind.Webcam;
    }

    internal static bool IsFacecam(string? plainName) => ContainsAny(plainName ?? string.Empty, "facecam", "face cam");

    /// <summary>
    /// Heuristic: most Windows-listed USB video devices are UVC. Names that look like
    /// vendor capture suites without a UVC hint stay honest about needing the vendor driver.
    /// </summary>
    public static bool LooksUvcClassCompliant(string plainName, CameraDeviceKind kind)
    {
        var name = plainName ?? string.Empty;
        if (ContainsAny(name, "magewell", "blackmagic", "decklink", "intensity", "ultraStudio"))
        {
            // Often vendor-driver paths; still usable once Windows lists them.
            return false;
        }

        if (kind == CameraDeviceKind.CaptureCard
            && ContainsAny(name, "elgato")
            && ContainsAny(name, "4k60 pro", "4k60 s+", "hd60 pro"))
        {
            // PCIe / proprietary Elgato cards — not class-compliant UVC dongles.
            return false;
        }

        return true;
    }

    private static bool ContainsAny(string haystack, params string[] needles)
    {
        foreach (var needle in needles)
        {
            if (haystack.Contains(needle, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
