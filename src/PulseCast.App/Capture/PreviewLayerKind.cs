namespace PulseCast.App.Capture;

/// <summary>Short overlay catalog. Camera/card/virtual bind in 3.2; phone stays stub until 3.3.</summary>
public enum PreviewLayerKind
{
    /// <summary>Camera layer — binds to a UVC webcam by plain name (3.2).</summary>
    CameraStub,

    /// <summary>Placeholder phone until phone-as-a-source (3.3).</summary>
    PhoneStub,

    /// <summary>Capture card layer — binds to a UVC HDMI dongle by plain name (3.2).</summary>
    CaptureCardStub,

    /// <summary>Virtual camera layer — binds when Windows lists it (3.2).</summary>
    VirtualCameraStub,

    Image,

    Text
}
