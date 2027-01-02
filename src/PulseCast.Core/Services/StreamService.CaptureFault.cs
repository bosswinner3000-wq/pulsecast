using PulseCast.App.Capture;

namespace PulseCast.App.Services;

public sealed partial class StreamService
{
    private const string CaptureLostMessage = "Capture source closed or audio device lost.";

    internal CaptureSession? ActiveCapture => _captureSession;

    /// <summary>A faulted capture sends nothing more, so waiting for the encoder cannot succeed.</summary>
    private void CancelLaunchForCaptureFault()
    {
        try { Volatile.Read(ref _launchCts)?.Cancel(); } catch (ObjectDisposedException) { /* launch finished */ }
    }

    /// <summary>Covers a fault that happened before the launch token existed.</summary>
    private void ThrowIfCaptureFaulted()
    {
        if (_captureSession is { HasFatalFault: true } session)
        {
            throw new InvalidOperationException(session.LastFailure ?? CaptureLostMessage);
        }
    }

    /// <summary>Whether a failed launch should be reported as the capture fault behind it.</summary>
    private bool CaptureFaultEndedLaunch(CancellationToken sessionToken)
        => !_privacyEnding && !sessionToken.IsCancellationRequested && _captureSession is { HasFatalFault: true };
}
