using PulseCast.App.Capture;
using PulseCast.App.Capture.Camera;

namespace PulseCast.App.Tests.Fakes;

/// <summary>
/// Deterministic camera/card factory for CI. Opens simulated solid-color sources
/// and can refuse opens to exercise fallback.
/// </summary>
internal sealed class FakeCameraCaptureSourceFactory : ICameraCaptureSourceFactory
{
    private readonly byte _b;
    private readonly byte _g;
    private readonly byte _r;

    public FakeCameraCaptureSourceFactory(byte b = 11, byte g = 22, byte r = 33)
    {
        _b = b;
        _g = g;
        _r = r;
    }

    public string BackendDescription => "Fake camera capture (solid frames for CI).";

    public bool FailOpen { get; set; }

    /// <summary>Widen the open window so concurrent pump syncs can race in tests.</summary>
    public int OpenDelayMs { get; set; }

    public List<SimulatedCameraCaptureSource> Opened { get; } = new();

    public IVideoCaptureSource? TryOpen(CameraDeviceInfo device, CameraCaptureMode mode)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(mode);
        if (OpenDelayMs > 0)
        {
            Thread.Sleep(OpenDelayMs);
        }

        if (FailOpen)
        {
            return null;
        }

        var source = new SimulatedCameraCaptureSource(device, mode, _b, _g, _r);
        Opened.Add(source);
        return source;
    }
}
