using System.IO.Pipes;
using PulseCast.App.Capture;
using PulseCast.App.Capture.Camera;
using PulseCast.App.Services;

namespace PulseCast.EnginePerf;

/// <summary>
/// The only file that touches engine types. Update it here when engine code moves.
/// </summary>
internal sealed class EngineAdapter : IAsyncDisposable
{
    // A very high rate removes pacer waiting, so the gap between output frames is engine work.
    private const double UnpacedFrameRate = 100_000;

    private readonly StreamService _service;
    private readonly CaptureSession _session;
    private readonly CapturePipeBridge _bridge;
    private readonly NamedPipeClientStream _reader;
    private readonly PreviewLayer? _camera;
    private readonly byte[] _output;
    private readonly byte[][] _screen;
    private readonly byte[][] _cameraFrames;
    private int _fed;
    private int _lastMarker = -1;

    public EngineAdapter(byte[][] screen, byte[][] cameraFrames, bool camera, bool replay)
    {
        _screen = screen;
        _cameraFrames = cameraFrames;
        _service = new StreamService(
            _ => throw new InvalidOperationException("The performance test never starts a process."),
            new CameraDeviceHub(new SimulatedCameraDeviceEnumerator(), new SimulatedCameraHotPlugWatcher()),
            new SimulatedCameraCaptureSourceFactory());
        _session = new CaptureSession(null, null, null, mixer: _service.Mixer);

        if (camera)
        {
            _camera = _service.Layers.AddFromCatalog(PreviewLayerKind.CameraStub);
        }

        if (replay)
        {
            _service.Replay.Enable();
        }

        _service.AttachPreviewOutputs();
        _bridge = new CapturePipeBridge(
            _session, Frames.Width, Frames.Height, UnpacedFrameRate, CompositionMode.Letterbox,
            _service.Preview, _service.Layers, _service.Vertical, _service.VerticalPreview);
        _bridge.DisableCatchUp(UnpacedFrameRate);
        _output = new byte[_bridge.VideoWidth * _bridge.VideoHeight * 4];
        _reader = new NamedPipeClientStream(".", Path.GetFileName(_bridge.VideoPipePath), PipeDirection.In, PipeOptions.Asynchronous);
    }

    public int ReplayFrames => _service.Replay.BufferedFrameCount;

    public async Task StartAsync(CancellationToken token)
    {
        _bridge.BeginAccept();
        await _reader.ConnectAsync(token);
        Feed();
        await NextFrameAsync(token);
    }

    /// <summary>Returns once the next distinct frame has fully arrived from the pipe.</summary>
    public async Task NextFrameAsync(CancellationToken token)
    {
        while (true)
        {
            // The pump is blocked writing this frame, so the next input is queued before it loops.
            await _reader.ReadExactlyAsync(_output.AsMemory(0, 4), token);
            var marker = _output[0];
            var fresh = marker != _lastMarker;
            if (fresh)
            {
                _lastMarker = marker;
                Feed();
            }

            await _reader.ReadExactlyAsync(_output.AsMemory(4), token);
            if (fresh)
            {
                return;
            }
        }
    }

    public bool OverlayVisible()
    {
        // Centre of the default camera box.
        var offset = ((int)(Frames.Height * 0.78) * Frames.Width + (int)(Frames.Width * 0.82)) * 4;
        return _output[offset + 2] == Frames.CameraRed && _output[offset + 1] == Frames.CameraGreen;
    }

    private void Feed()
    {
        var i = _fed++;
        _camera?.SetSourceBgra(_cameraFrames[i % _cameraFrames.Length].AsSpan(), Frames.CameraWidth, Frames.CameraHeight);
        var stamp = _session.Clock.Timestamp100Ns();
        _session.VideoQueue.TryEnqueue(new VideoFrameSample(Frames.Width, Frames.Height, stamp, _session.Generation, _screen[i % _screen.Length], ownsBuffer: false));
    }

    public async ValueTask DisposeAsync()
    {
        await _bridge.DisposeAsync();
        await _reader.DisposeAsync();
        await _session.DisposeAsync();
        await _service.DisposeAsync();
    }
}
