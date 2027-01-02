namespace PulseCast.App.Capture.Camera;

/// <summary>Lists video capture devices Windows (or a sim) currently exposes.</summary>
public interface ICameraDeviceEnumerator
{
    /// <summary>Backend label for honesty (Media Foundation, Windows.Media.Capture, sim).</summary>
    string BackendDescription { get; }

    IReadOnlyList<CameraDeviceInfo> Enumerate();
}

/// <summary>For enumerators that report a failed listing without throwing.</summary>
internal interface ICameraListingStatus
{
    bool LastListingFailed { get; }
}
