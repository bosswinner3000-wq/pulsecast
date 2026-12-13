using System.Diagnostics;

namespace PulseCast.App.Capture;

/// <summary>
/// Composes WGC/D3D11-sourced CPU BGRA frames onto a fixed encoder canvas
/// (scale / crop / letterbox). This is the honest post-readback composition path:
/// it does not claim GPU-resident composition or zero-copy texture submission to
/// NVENC/QSV/AMF. Camera overlay is deferred (see docs/MILESTONE-1.4.md).
/// </summary>
public sealed class D3D11FrameCompositor
{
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

    public byte[] Compose(ReadOnlySpan<byte> sourceBgra, int srcWidth, int srcHeight, CopyAccounting? copies = null)
    {
        if (srcWidth <= 0 || srcHeight <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(srcWidth));
        }

        var sw = Stopwatch.StartNew();
        byte[] payload;
        if (srcWidth == OutputWidth && srcHeight == OutputHeight && Mode != CompositionMode.Crop)
        {
            // Identity path still copies so the pipe owns a stable buffer.
            payload = sourceBgra.Slice(0, OutputWidth * OutputHeight * 4).ToArray();
        }
        else
        {
            payload = Mode switch
            {
                CompositionMode.Crop => BgraScaler.FitCrop(sourceBgra, srcWidth, srcHeight, OutputWidth, OutputHeight),
                CompositionMode.Scale => BgraScaler.FitScale(sourceBgra, srcWidth, srcHeight, OutputWidth, OutputHeight),
                _ => BgraScaler.FitLetterbox(sourceBgra, srcWidth, srcHeight, OutputWidth, OutputHeight)
            };
            copies?.AddCpuFormatConversion(payload.Length);
        }

        sw.Stop();
        var stamp = Stopwatch.GetTimestamp();
        // Convert QPC ticks to 100-ns units for telemetry windows.
        var stamp100Ns = (long)(stamp * (10_000_000.0 / Stopwatch.Frequency));
        Telemetry.RecordCompose(sw.Elapsed, stamp100Ns);
        return payload;
    }
}
