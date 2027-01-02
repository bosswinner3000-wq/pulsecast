using PulseCast.App.Capture;
using PulseCast.App.Tests.Fakes;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>
/// Fake WGC/WASAPI sources drive the real CaptureSession + pipe bridge so CI
/// can exercise overlay composition without a Dell display or audio device.
/// </summary>
public class FakeCaptureLayerPipelineTests
{
    [Fact]
    public async Task FakeVideoSource_FeedsSession_AndOverlayLandsOnPipe()
    {
        await using var video = new FakeVideoCaptureSource(4, 4, 9, 8, 7);
        await using var session = new CaptureSession(video, null, null);
        await session.StartAsync();

        var preview = new PreviewFrameSlot();
        var layers = new PreviewLayerGraph();
        var cam = layers.AddFromCatalog(PreviewLayerKind.CameraStub);
        cam.X = 0.5f;
        cam.Y = 0.5f;
        cam.Width = 0.5f;
        cam.Height = 0.5f;
        cam.StubB = 50;
        cam.StubG = 51;
        cam.StubR = 52;

        await using var bridge = new CapturePipeBridge(session, 4, 4, frameRate: 30, preview: preview, layers: layers);
        bridge.BeginAccept();
        using var client = PipeTestIo.Connect(bridge.VideoPipePath);

        var frame = new byte[4 * 4 * 4];
        Assert.Equal(frame.Length, await PipeTestIo.ReadExactAsync(client, frame, PipeTestIo.DefaultReadTimeout));
        Assert.Equal(9, frame[0]);
        Assert.Equal(8, frame[1]);
        Assert.Equal(7, frame[2]);
        var i = SyntheticFrames.PixelIndex(4, 3, 3);
        Assert.Equal(50, frame[i]);
        Assert.Equal(51, frame[i + 1]);
        Assert.Equal(52, frame[i + 2]);
        Assert.True(preview.TryGetLatest(out var slot, out _, out _));
        Assert.Equal(frame, slot);
        Assert.True(video.FramesEmitted >= 1);
        Assert.True(session.Copies.GpuToCpuBytes > 0);
    }

    [Fact]
    public async Task FakeAudioSources_MixIntoAudioPipe()
    {
        await using var mic = new FakeAudioCaptureSource(AudioEndpointRole.Microphone);
        await using var loop = new FakeAudioCaptureSource(AudioEndpointRole.Loopback);
        await using var session = new CaptureSession(null, mic, loop);
        await session.StartAsync();

        await using var bridge = new CapturePipeBridge(session, 4, 2, frameRate: 1);
        bridge.BeginAccept();
        using var audio = PipeTestIo.Connect(bridge.AudioPipePath);

        var quantum = new byte[CaptureSession.MixQuantumBytes];
        Assert.Equal(quantum.Length, await PipeTestIo.ReadExactAsync(audio, quantum, PipeTestIo.DefaultReadTimeout));

        // The client can observe pipe bytes before the pump increments the
        // published-audio counter. Wait on that counter instead of racing it.
        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (DateTime.UtcNow < deadline
               && (mic.ChunksEmitted < 1
                   || loop.ChunksEmitted < 1
                   || session.Copies.AudioChunksPublished < 1))
        {
            await Task.Delay(10);
        }

        Assert.True(mic.ChunksEmitted >= 1, "Microphone fake source emitted no chunks before the wait deadline.");
        Assert.True(loop.ChunksEmitted >= 1, "Loopback fake source emitted no chunks before the wait deadline.");
        Assert.True(
            session.Copies.AudioChunksPublished >= 1,
            "Audio pipe published no mixed chunks before the wait deadline.");
    }

    [Fact]
    public async Task FakeVideoClose_FaultsSession_AndPrivacyStopsFrames()
    {
        await using var video = new FakeVideoCaptureSource(4, 2, 1, 2, 3, interval: TimeSpan.FromMilliseconds(10));
        await using var session = new CaptureSession(video, null, null);
        var faulted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        session.CaptureFaulted += () => faulted.TrySetResult();
        await session.StartAsync();

        video.CloseSource();
        await faulted.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.True(session.HasFatalFault);
        Assert.True(session.Privacy.IsPrivacyOff);
        Assert.Contains("closed", session.LastFailure, StringComparison.OrdinalIgnoreCase);
    }

    [Fact(Timeout = 15000)]
    public async Task FakeAudioDeviceLost_FaultsSession()
    {
        await using var mic = new FakeAudioCaptureSource(AudioEndpointRole.Microphone);
        await using var session = new CaptureSession(null, mic, null);
        var faulted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        session.CaptureFaulted += () => faulted.TrySetResult();
        await session.StartAsync();

        var emitDeadline = DateTime.UtcNow.AddSeconds(3);
        while (DateTime.UtcNow < emitDeadline && mic.ChunksEmitted < 1)
        {
            await Task.Delay(10);
        }

        Assert.True(mic.ChunksEmitted >= 1, "Fake microphone emitted no chunks before device-loss.");
        mic.LoseDevice();
        await faulted.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.True(session.HasFatalFault);
        Assert.True(session.Privacy.IsPrivacyOff);
        await session.StopAsync().WaitAsync(TimeSpan.FromSeconds(3));
    }

    [Fact(Timeout = 15000)]
    public async Task PrivacyOff_StopsFakeSourceAdmission_ThenResumePublishesOverlay()
    {
        await using var video = new FakeVideoCaptureSource(4, 4, 4, 5, 6, interval: TimeSpan.FromMilliseconds(10));
        await using var session = new CaptureSession(video, null, null);
        await session.StartAsync();

        var preview = new PreviewFrameSlot();
        var layers = new PreviewLayerGraph();
        var cam = layers.AddFromCatalog(PreviewLayerKind.CameraStub);
        cam.X = 0f;
        cam.Y = 0f;
        cam.Width = 1f;
        cam.Height = 1f;
        cam.StubB = 80;
        cam.StubG = 81;
        cam.StubR = 82;

        await using var bridge = new CapturePipeBridge(session, 4, 4, frameRate: 30, preview: preview, layers: layers);
        bridge.BeginAccept();
        using var client = PipeTestIo.Connect(bridge.VideoPipePath);

        var first = new byte[4 * 4 * 4];
        Assert.Equal(first.Length, await PipeTestIo.ReadExactAsync(client, first, PipeTestIo.DefaultReadTimeout));
        Assert.Equal(80, first[0]);

        session.PrivacyOff();
        preview.ShowPrivacyCover();
        var coverDeadline = DateTime.UtcNow.AddSeconds(2);
        while (DateTime.UtcNow < coverDeadline
               && (!preview.IsPrivacyCoverVisible || preview.TryGetLatest(out _, out _, out _)))
        {
            await Task.Delay(10);
        }

        Assert.True(preview.IsPrivacyCoverVisible);
        Assert.False(preview.TryGetLatest(out _, out _, out _));

        // Resume first: while privacy is off, the pump may cover the preview again.
        session.Privacy.EnableCapture();
        preview.ClearPrivacyCover();
        var second = new byte[4 * 4 * 4];
        Assert.Equal(second.Length, await PipeTestIo.ReadExactAsync(client, second, TimeSpan.FromSeconds(5)));
        Assert.Equal(80, second[0]);

        var previewDeadline = DateTime.UtcNow.AddSeconds(3);
        byte[]? slot = null;
        var republished = false;
        while (DateTime.UtcNow < previewDeadline)
        {
            if (preview.TryGetLatest(out slot, out _, out _) && slot.Length == second.Length)
            {
                republished = true;
                break;
            }

            await Task.Delay(15);
        }

        Assert.True(republished, "Preview was not republished before the wait deadline.");
        Assert.Equal(second.Length, slot!.Length);
        Assert.Equal(80, slot[0]);
        Assert.False(preview.IsPrivacyCoverVisible);
    }
}
