namespace PulseCast.App.Capture;

public interface IVideoCaptureSource : IAsyncDisposable
{
    string DisplayName { get; }
    int Width { get; }
    int Height { get; }
    int Generation { get; }
    bool IsClosed { get; }

    /// <summary>Native failure code for an unexpected close, when the backend supplies one.</summary>
    int? FailureHResult => null;

    event Action? SourceClosed;
    event Action<int, int>? SizeChanged;

    Task StartAsync(BoundedSampleQueue<VideoFrameSample> sink, PrivacyGate privacy, CopyAccounting copies, CancellationToken cancellationToken);
    Task StopAsync();
}
