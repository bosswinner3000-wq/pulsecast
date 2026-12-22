namespace PulseCast.App.Capture;

/// <summary>Short overlay catalog. Device entries stay stubs until 3.2/3.3.</summary>
public enum PreviewLayerKind
{
    /// <summary>Placeholder camera until a real source/picker lands (3.2).</summary>
    CameraStub,

    /// <summary>Placeholder phone until phone-as-a-source (3.3).</summary>
    PhoneStub,

    /// <summary>Placeholder capture card until UVC device support (3.2).</summary>
    CaptureCardStub,

    /// <summary>Placeholder virtual camera until input support (3.2).</summary>
    VirtualCameraStub,

    Image,

    Text
}
