namespace PulseCast.App.Capture;

public interface IAudioCaptureSource : IAsyncDisposable
{
    AudioEndpointInfo Endpoint { get; }
    int Generation { get; }
    bool IsLost { get; }

    event Action? DeviceLost;

    Task StartAsync(BoundedSampleQueue<AudioChunkSample> sink, PrivacyGate privacy, CopyAccounting copies, CancellationToken cancellationToken);
    Task StopAsync();
}
