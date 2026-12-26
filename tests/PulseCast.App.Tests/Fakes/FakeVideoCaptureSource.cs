using PulseCast.App.Capture;

namespace PulseCast.App.Tests.Fakes;

/// <summary>
/// Deterministic stand-in for WGC capture. Emits cloned synthetic BGRA frames
/// so CI can exercise the compose/overlay/preview path without a Dell display.
/// </summary>
internal sealed class FakeVideoCaptureSource : IVideoCaptureSource
{
    private readonly byte[] _frame;
    private readonly TimeSpan _interval;
    private CancellationTokenSource? _cts;
    private Task? _loop;
    private int _generation;
    private int _closed;

    public FakeVideoCaptureSource(
        int width,
        int height,
        byte b,
        byte g,
        byte r,
        TimeSpan? interval = null,
        string displayName = "Fake display")
    {
        if (width <= 0 || height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width));
        }

        Width = width;
        Height = height;
        DisplayName = displayName;
        _frame = SyntheticFrames.Solid(width, height, b, g, r);
        _interval = interval ?? TimeSpan.FromMilliseconds(15);
    }

    public FakeVideoCaptureSource(
        int width,
        int height,
        byte[] frame,
        TimeSpan? interval = null,
        string displayName = "Fake display")
    {
        if (width <= 0 || height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width));
        }

        ArgumentNullException.ThrowIfNull(frame);
        var expected = checked(width * height * 4);
        if (frame.Length < expected)
        {
            throw new ArgumentException("BGRA buffer shorter than width*height*4.", nameof(frame));
        }

        Width = width;
        Height = height;
        DisplayName = displayName;
        _frame = frame.AsSpan(0, expected).ToArray();
        _interval = interval ?? TimeSpan.FromMilliseconds(15);
    }

    public string DisplayName { get; }
    public int Width { get; }
    public int Height { get; }
    public int Generation => Volatile.Read(ref _generation);
    public bool IsClosed => Volatile.Read(ref _closed) != 0;
    public int FramesEmitted { get; private set; }

    public event Action? SourceClosed;
    public event Action<int, int>? SizeChanged;

    public Task StartAsync(
        BoundedSampleQueue<VideoFrameSample> sink,
        PrivacyGate privacy,
        CopyAccounting copies,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sink);
        ArgumentNullException.ThrowIfNull(privacy);
        ArgumentNullException.ThrowIfNull(copies);

        Interlocked.Increment(ref _generation);
        _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var token = _cts.Token;
        var generation = Generation;
        _loop = Task.Run(async () =>
        {
            long timestamp = 0;
            while (!token.IsCancellationRequested && !IsClosed)
            {
                if (privacy.TryAdmit())
                {
                    var copy = (byte[])_frame.Clone();
                    copies.AddGpuToCpu(copy.Length);
                    sink.TryEnqueue(new VideoFrameSample(Width, Height, timestamp, generation, copy));
                    FramesEmitted++;
                    timestamp += 333_333;
                }

                try
                {
                    await Task.Delay(_interval, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }, CancellationToken.None);

        return Task.CompletedTask;
    }

    public async Task StopAsync()
    {
        try { _cts?.Cancel(); } catch { /* ignore */ }
        if (_loop is not null)
        {
            try { await _loop.ConfigureAwait(false); } catch { /* ignore */ }
        }

        _loop = null;
        _cts?.Dispose();
        _cts = null;
    }

    public void CloseSource()
    {
        if (Interlocked.Exchange(ref _closed, 1) != 0)
        {
            return;
        }

        SourceClosed?.Invoke();
    }

    public void RaiseSizeChanged(int width, int height) => SizeChanged?.Invoke(width, height);

    public async ValueTask DisposeAsync() => await StopAsync().ConfigureAwait(false);
}
