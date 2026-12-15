using System.Diagnostics;

namespace PulseCast.App.Capture;

/// <summary>
/// Composes WGC/D3D11-sourced CPU BGRA frames onto a fixed encoder canvas
/// (scale / crop / letterbox). This is the honest post-readback composition path:
/// it does not claim GPU-resident composition or zero-copy texture submission to
/// NVENC/QSV/AMF. Overlay layers (including a stub camera) are applied after
/// Compose by <see cref="LayerOverlayCompositor"/> (Milestone 2.2).
/// </summary>
public sealed class D3D11FrameCompositor
{
    private readonly Stopwatch _composeClock = new();
    private byte[]? _canvas;

    public D3D11FrameCompositor(int outputWidth, int outputHeight, CompositionMode mode = CompositionMode.Letterbox)
    {
        if (outputWidth <= 0 || outputHeight <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(outputWidth));
        }

        OutputWidth = BgraScaler.EvenFloor(outputWidth);
        OutputHeight = BgraScaler.EvenFloor(outputHeight);
        Mode = mode;
        Telemetry = new PipelineTelemetry();
    }

    public int OutputWidth { get; }
    public int OutputHeight { get; }
    public CompositionMode Mode { get; }
    public PipelineTelemetry Telemetry { get; }

    /// <summary>Always cpu-bgra for this bridge; kept explicit for diagnostics.</summary>
    public string BridgePath => "cpu-bgra-after-d3d11-readback";

    /// <summary>
    /// Composes into a canvas this instance reuses. The returned buffer is valid
    /// until the next <see cref="Compose"/> call on this instance; callers that
    /// outlive that call must copy.
    /// </summary>
    public byte[] Compose(ReadOnlySpan<byte> sourceBgra, int srcWidth, int srcHeight, CopyAccounting? copies = null)
    {
        if (srcWidth <= 0 || srcHeight <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(srcWidth));
        }

        var bytes = checked(OutputWidth * OutputHeight * 4);
        if (_canvas is null || _canvas.Length != bytes)
        {
            _canvas = new byte[bytes];
        }

        _composeClock.Restart();
        if (srcWidth == OutputWidth && srcHeight == OutputHeight && Mode != CompositionMode.Crop)
        {
            // Identity still copies so the next source reuse cannot race the pipe write.
            sourceBgra.Slice(0, bytes).CopyTo(_canvas);
        }
        else
        {
            switch (Mode)
            {
                case CompositionMode.Crop:
                    BgraScaler.FitCropInto(sourceBgra, srcWidth, srcHeight, _canvas, OutputWidth, OutputHeight);
                    break;
                case CompositionMode.Scale:
                    BgraScaler.FitScaleInto(sourceBgra, srcWidth, srcHeight, _canvas, OutputWidth, OutputHeight);
                    break;
                default:
                    BgraScaler.FitLetterboxInto(sourceBgra, srcWidth, srcHeight, _canvas, OutputWidth, OutputHeight);
                    break;
            }

            copies?.AddCpuFormatConversion(bytes);
        }

        _composeClock.Stop();
        var stamp = Stopwatch.GetTimestamp();
        // Convert QPC ticks to 100-ns units for telemetry windows.
        var stamp100Ns = (long)(stamp * (10_000_000.0 / Stopwatch.Frequency));
        Telemetry.RecordCompose(_composeClock.Elapsed, stamp100Ns);
        return _canvas;
    }
}
