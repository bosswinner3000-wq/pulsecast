namespace PulseCast.App.Capture;

/// <summary>How StreamService feeds FFmpeg inputs for a session.</summary>
public enum CaptureInputKind
{
    /// <summary>Existing lavfi synthetic testsrc2 + sine (Milestone 1.2 path).</summary>
    Synthetic = 0,

    /// <summary>WGC video + WASAPI mic/loopback via CPU named-pipe bridge.</summary>
    WindowsCapture = 1
}
