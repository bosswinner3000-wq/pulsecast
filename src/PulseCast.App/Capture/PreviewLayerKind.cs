namespace PulseCast.App.Capture;

/// <summary>Short overlay catalog. Camera/card/virtual (3.2); phone USB / Link / browser (3.3).</summary>
public enum PreviewLayerKind
{
    /// <summary>Camera layer — binds to a UVC webcam by plain name (3.2).</summary>
    CameraStub,

    /// <summary>Phone layer — USB webcam mode, Windows connected camera, or browser pair (3.3).</summary>
    PhoneStub,

    /// <summary>Capture card layer — binds to a UVC HDMI dongle by plain name (3.2).</summary>
    CaptureCardStub,

    /// <summary>Virtual camera layer — binds when Windows lists it (3.2).</summary>
    VirtualCameraStub,

    Image,

    Text
}
