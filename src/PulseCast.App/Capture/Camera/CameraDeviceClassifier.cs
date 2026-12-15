namespace PulseCast.App.Capture.Camera;

/// <summary>Maps Windows-friendly names to webcam / capture card / virtual camera.</summary>
public static class CameraDeviceClassifier
{
    public static CameraDeviceKind Classify(string plainName)
    {
        var name = plainName ?? string.Empty;
        if (ContainsAny(name, "virtual", "obs virtual", "manycam", "snap camera", "mmhmm"))
        {
            return CameraDeviceKind.VirtualCamera;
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
