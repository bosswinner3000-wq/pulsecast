namespace PulseCast.App.Capture;

/// <summary>
/// Immediate privacy-off gate: blocks new samples and flushes bounded queues.
/// </summary>
public sealed class PrivacyGate
{
    private int _privacyOff; // 0 = on (capture allowed), 1 = off

    public bool IsPrivacyOff => Volatile.Read(ref _privacyOff) != 0;

    public event Action? PrivacyOffRequested;

    public event Action? CaptureEnabled;

    public void EnableCapture()
    {
        if (Interlocked.Exchange(ref _privacyOff, 0) != 0)
        {
            CaptureEnabled?.Invoke();
        }
    }

    public void PrivacyOff(params BoundedSampleQueue<VideoFrameSample>[] videoQueues)
    {
        Interlocked.Exchange(ref _privacyOff, 1);
        foreach (var q in videoQueues)
        {
            q.Flush();
        }

        PrivacyOffRequested?.Invoke();
    }

    public void PrivacyOff(
        BoundedSampleQueue<VideoFrameSample> video,
        BoundedSampleQueue<AudioChunkSample> mic,
        BoundedSampleQueue<AudioChunkSample> loopback)
    {
        Interlocked.Exchange(ref _privacyOff, 1);
        video.Flush();
        mic.Flush();
        loopback.Flush();
        PrivacyOffRequested?.Invoke();
    }

    public bool TryAdmit() => !IsPrivacyOff;
}
