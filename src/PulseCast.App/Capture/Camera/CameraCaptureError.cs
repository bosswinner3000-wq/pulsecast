using System.Runtime.InteropServices;

namespace PulseCast.App.Capture.Camera;

internal static class CameraCaptureError
{
    private const int AccessDenied = unchecked((int)0x80070005);
    private const int SharingViolation = unchecked((int)0x80070020);
    private const int Busy = unchecked((int)0x800700AA);
    private const int FileNotFound = unchecked((int)0x80070002);
    private const int ElementNotFound = unchecked((int)0x80070490);
    private const int AttributeNotFound = unchecked((int)0xC00D36E6);
    // Media Foundation codes seen when a camera is unplugged or lost.
    private const int HardwareFailedStartStreaming = unchecked((int)0xC00D3704); // MF_E_HW_MFT_FAILED_START_STREAMING
    private const int DeviceInvalidated = unchecked((int)0xC00D3EA2); // MF_E_VIDEO_RECORDING_DEVICE_INVALIDATED
    private const int DevicePreempted = unchecked((int)0xC00D3EA3); // MF_E_VIDEO_RECORDING_DEVICE_PREEMPTED

    public static string UserMessage(int hresult) => UserMessageOrDefault(
        hresult,
        "The camera could not be opened. Reconnect it or choose another camera, then retry.");

    public static string UserMessageOrDefault(int hresult, string fallback) => hresult switch
    {
        AccessDenied => "Camera access is blocked. Allow camera access in Windows privacy settings, then retry.",
        SharingViolation or Busy => "The camera is in use by another app. Close that app's camera, then retry.",
        FileNotFound or ElementNotFound or AttributeNotFound => "Camera not found. Reconnect it, then refresh the camera list and choose it again.",
        HardwareFailedStartStreaming or DeviceInvalidated or DevicePreempted =>
            "Camera disconnected. Reconnect it or choose another camera.",
        _ => fallback
    };

    public static InvalidOperationException Exception(int hresult, Exception? inner = null) =>
        new(UserMessage(hresult), inner ?? new COMException(string.Empty, hresult));
}
