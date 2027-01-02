using System.Runtime.InteropServices;
using PulseCast.App.Capture;
using PulseCast.App.Capture.Wgc;
using PulseCast.App.Services;
using PulseCast.App.Tests.Fakes;
using Xunit;

namespace PulseCast.App.Tests;

public class FrameProcessingTests
{
    private const int W = 4;
    private const int H = 2;
    private const int Bytes = W * H * 4;

    [Fact]
    public async Task Pump_ComposesOnlyNewestQueuedFrame()
    {
        await using var session = new CaptureSession(null, null, null);
        var released = 0;
        for (byte i = 1; i <= 3; i++)
        {
            var sample = Sample(i);
            sample.ReleaseOnDispose(_ => Interlocked.Increment(ref released));
            session.VideoQueue.TryEnqueue(sample);
        }

        await using var bridge = new CapturePipeBridge(session, W, H, frameRate: 30);
        bridge.BeginAccept();
        using var client = PipeTestIo.Connect(bridge.VideoPipePath);

        Assert.Equal(3, await ReadAsync(client));
        Assert.Equal(3, await ReadAsync(client));
        Assert.Equal(1, bridge.Compositor.Telemetry.ComposeSamples);
        Assert.Equal(3, Volatile.Read(ref released));
    }

    [Fact]
    public async Task Pump_HoldsFramesBetweenSlots_AndShowsFinalFrame()
    {
        await using var session = new CaptureSession(null, null, null);
        const int fps = 2;
        var reads = 0;
        var frames = new[] { new FakeFrame(20), new FakeFrame(30), new FakeFrame(40) };
        var finalHeld = false;
        DeferredFrameReadback<FakeFrame>? source = null;
        source = Source(session.VideoQueue, session.Privacy, session.Copies, () =>
        {
            if (Interlocked.Increment(ref reads) != 1)
            {
                return;
            }

            // The screen changes three times and then stays static. Offering from the
            // pump's own read puts the changes before the next slot however slow the runner is.
            foreach (var frame in frames)
            {
                source!.Offer(frame);
            }

            finalHeld = !frames[2].Disposed;
        });
        using var owned = source;
        await using var bridge = new CapturePipeBridge(session, W, H, frameRate: fps);
        bridge.BeginAccept();
        using var client = PipeTestIo.Connect(bridge.VideoPipePath);

        source.Offer(new FakeFrame(10));
        Assert.Equal(10, await ReadAsync(client));
        Assert.True(frames[0].Disposed);
        Assert.True(frames[1].Disposed);
        Assert.True(finalHeld, "The newest frame should wait for the next slot.");

        // A late pump first fills missed slots with the old frame, up to this limit.
        var next = await ReadAsync(client);
        var maxRepeats = new CaptureFramePacer(fps).MaxCatchUpFrames;
        for (var i = 0; i < maxRepeats && next == 10; i++)
        {
            next = await ReadAsync(client);
        }

        Assert.Equal(40, next);
        Assert.Equal(40, await ReadAsync(client));
        Assert.Equal(2, Volatile.Read(ref reads));
        Assert.Equal(2, bridge.Compositor.Telemetry.ComposeSamples);
        Assert.True(frames[2].Disposed);
    }

    [Fact]
    public async Task Pump_ComposesAtMostOncePerOutputSlot()
    {
        await using var session = new CaptureSession(null, null, null);
        using var source = Source(session.VideoQueue, session.Privacy, session.Copies);
        await using var bridge = new CapturePipeBridge(session, W, H, frameRate: 20);
        bridge.BeginAccept();
        using var client = PipeTestIo.Connect(bridge.VideoPipePath);
        source.Offer(new FakeFrame(1));

        const int slots = 6;
        var read = 0;
        // A stalled runner can fill the first reads with catch-up repeats.
        while (read < slots || (read < 200 && bridge.Compositor.Telemetry.ComposeSamples < 2))
        {
            await ReadAsync(client);
            read++;
            for (var j = 0; j < 5; j++)
            {
                source.Offer(new FakeFrame(2));
            }
        }

        Assert.InRange(bridge.Compositor.Telemetry.ComposeSamples, 2, read + 1);
    }

    [Fact]
    public async Task Pump_SlowProcessing_DoesNotAddIdlePeriod()
    {
        await using var session = new CaptureSession(null, null, null);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var gaps = new List<double>();
        double? finished = null;
        DeferredFrameReadback<FakeFrame>? source = null;
        source = Source(session.VideoQueue, session.Privacy, session.Copies, () =>
        {
            if (finished is { } end)
            {
                gaps.Add(clock.Elapsed.TotalMilliseconds - end);
            }

            Thread.Sleep(450); // Longer than the 400 ms output period.
            finished = clock.Elapsed.TotalMilliseconds;
            source!.Offer(new FakeFrame(2));
        });

        await using var bridge = new CapturePipeBridge(session, W, H, frameRate: 2.5);
        bridge.BeginAccept();
        source.Offer(new FakeFrame(1));
        using var client = PipeTestIo.Connect(bridge.VideoPipePath);
        // Catch-up repeats add output frames, so keep reading until four were composed.
        for (var i = 0; i < 4 || (i < 40 && bridge.Compositor.Telemetry.ComposeSamples < 4); i++)
        {
            await ReadAsync(client);
        }

        source.Dispose(); // Waits for any in-flight read, so gaps is safe to inspect.
        Assert.True(gaps.Count >= 3);
        Assert.True(gaps.Min() < 300, $"Pump idled {gaps.Min():F0} ms after a slow frame.");
    }

    [Fact]
    public async Task Stop_SkipsReadback_AndReplacementBridgeGetsHeldFrame()
    {
        await using var session = new CaptureSession(null, null, null);
        var reads = 0;
        using var source = Source(session.VideoQueue, session.Privacy, session.Copies, () => Interlocked.Increment(ref reads));
        var first = new CapturePipeBridge(session, W, H, frameRate: 30);
        first.BeginAccept();
        source.Offer(new FakeFrame(7));
        await first.DisposeAsync();
        Assert.Equal(0, Volatile.Read(ref reads));

        await using var second = new CapturePipeBridge(session, W, H, frameRate: 30);
        second.BeginAccept();
        using var client = PipeTestIo.Connect(second.VideoPipePath);
        Assert.Equal(7, await ReadAsync(client));
    }

    [Fact]
    public async Task Pump_PrivacyOffDuringCompose_DoesNotWriteFrame()
    {
        await using var session = new CaptureSession(null, null, null);
        var preview = new PreviewFrameSlot();
        var tripped = 0;
        preview.Changed += () =>
        {
            if (Interlocked.Exchange(ref tripped, 1) == 0)
            {
                session.Privacy.PrivacyOff(session.VideoQueue);
                session.Privacy.EnableCapture();
                session.VideoQueue.TryEnqueue(Sample(99));
            }
        };

        session.VideoQueue.TryEnqueue(Sample(50));
        await using var bridge = new CapturePipeBridge(session, W, H, frameRate: 30, preview: preview);
        bridge.BeginAccept();
        using var client = PipeTestIo.Connect(bridge.VideoPipePath);

        Assert.Equal(99, await ReadAsync(client));
    }

    [Fact]
    public void Deferred_PrivacyOff_DiscardsHeldFrame()
    {
        using var queue = new BoundedSampleQueue<VideoFrameSample>(3);
        queue.SetDeferredConsumer(true);
        var privacy = new PrivacyGate();
        var reads = 0;
        using var source = Source(queue, privacy, new CopyAccounting(), () => reads++);

        var held = new FakeFrame(1);
        source.Offer(held);
        Assert.False(held.Disposed);
        privacy.PrivacyOff(queue);
        Assert.True(held.Disposed);

        var blocked = new FakeFrame(2);
        source.Offer(blocked);
        Assert.True(blocked.Disposed);

        privacy.EnableCapture();
        queue.PullDeferred();
        Assert.Equal(0, reads);
        Assert.Equal(0, queue.Count);
    }

    [Fact]
    public void Deferred_PrivacyOffDuringReadback_DropsFrame()
    {
        using var queue = new BoundedSampleQueue<VideoFrameSample>(3);
        queue.SetDeferredConsumer(true);
        var privacy = new PrivacyGate();
        using var source = Source(queue, privacy, new CopyAccounting(), () =>
        {
            privacy.PrivacyOff(queue);
            privacy.EnableCapture();
        });

        source.Offer(new FakeFrame(1));
        queue.PullDeferred();
        Assert.Equal(0, queue.Count);
    }

    [Fact]
    public void Deferred_WithoutPump_ReadsImmediately_AndDisposeReleasesHeldFrame()
    {
        using var queue = new BoundedSampleQueue<VideoFrameSample>(3);
        var copies = new CopyAccounting();
        var source = Source(queue, new PrivacyGate(), copies);

        source.Offer(new FakeFrame(1));
        Assert.Equal(1, queue.Count);
        source.Offer(new FakeFrame(0, fail: true));
        Assert.Equal(1, copies.DroppedVideoFrames);

        queue.SetDeferredConsumer(true);
        var held = new FakeFrame(2);
        source.Offer(held);
        source.Dispose();
        Assert.True(held.Disposed);
    }

    [Fact]
    public void BufferPool_ReusesOnlyReturnedBuffersOfSameSize()
    {
        var pool = new FrameBufferPool();
        var a = pool.Rent(Bytes);
        var b = pool.Rent(Bytes);
        Assert.NotSame(a, b);

        var sample = new VideoFrameSample(W, H, 0, 0, a);
        sample.ReleaseOnDispose(pool.Return);
        sample.Dispose();
        sample.Dispose();
        Assert.Same(a, pool.Rent(Bytes));
        Assert.NotSame(a, pool.Rent(Bytes));

        pool.Return(a);
        Assert.Equal(Bytes * 2, pool.Rent(Bytes * 2).Length);
        pool.Return(a);
        Assert.NotSame(a, pool.Rent(Bytes));

        pool.Close();
        pool.Return(b);
        Assert.NotSame(b, pool.Rent(Bytes));
    }

    [Fact]
    public void Readback_ReusesStagingTextureAndBuffers()
    {
        D3D11Interop.CreateDevices(out var device, out var context, out var winrt);
        var first = D3D11Interop.CreateTestTexture(device, 8, 4, 11);
        var second = D3D11Interop.CreateTestTexture(device, 8, 4, 22);
        var larger = D3D11Interop.CreateTestTexture(device, 16, 8, 33);
        try
        {
            var copies = new CopyAccounting();
            using var readback = new D3D11Interop.Readback(device, context);
            using var held = readback.ReadTexture(first, 8, 4, 0, 0, copies);
            using (var other = readback.ReadTexture(second, 8, 4, 0, 0, copies))
            {
                Assert.Equal(22, other.Bgra[0]);
            }

            Assert.Equal(11, held.Bgra[held.ByteLength - 1]);
            Assert.Equal(1, readback.StagingTexturesCreated);

            using var cropped = readback.ReadTexture(second, 6, 2, 0, 0, copies);
            Assert.Equal(6 * 2 * 4, cropped.Bgra.Length);
            Assert.Equal(22, cropped.Bgra[cropped.ByteLength - 1]);
            Assert.Throws<InvalidOperationException>(() => readback.ReadTexture(second, 16, 8, 0, 0, copies));

            using var resized = readback.ReadTexture(larger, 16, 8, 0, 0, copies);
            Assert.Equal(33, resized.Bgra[0]);
            Assert.Equal(2, readback.StagingTexturesCreated);
        }
        finally
        {
            Marshal.Release(first);
            Marshal.Release(second);
            Marshal.Release(larger);
            winrt.Dispose();
            Marshal.Release(context);
            Marshal.Release(device);
        }
    }

    [Fact]
    public async Task PreviewOutputs_SkipCopyWhenIdle_AndFeedEachConsumer()
    {
        await using var service = new StreamService();
        service.AttachPreviewOutputs();
        const int w = 640, h = 360;
        var frame = SyntheticFrames.Solid(w, h, 7, 8, 9);
        service.Preview.Publish(frame, w, h);

        var before = GC.GetAllocatedBytesForCurrentThread();
        service.Preview.Publish(frame, w, h);
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < frame.Length / 4);

        service.VirtualCamera.Enable();
        Assert.True(service.VirtualCamera.TryStart(out _));
        service.Preview.Publish(frame, w, h);
        var copy = new byte[frame.Length];
        Assert.True(service.VirtualCamera.TryCopyLatest(copy, out var length));
        Assert.Equal(frame.Length, length);
        Assert.Equal(frame, copy);

        // A smaller frame must not carry stale bytes from the reused buffer.
        var small = SyntheticFrames.Solid(W, H, 5, 5, 5);
        service.Preview.Publish(small, W, H);
        Assert.True(service.VirtualCamera.TryCopyLatest(copy, out length));
        Assert.Equal(Bytes, length);
        service.VirtualCamera.Disable();

        service.Studio.Enable();
        service.Preview.Publish(small, W, H);
        Assert.True(service.Studio.HasPreviewFrame);
        service.Studio.Disable();

        service.Replay.Enable(10);
        service.Preview.Publish(small, W, H);
        Assert.True(service.Replay.WaitForPendingEncodes(TimeSpan.FromSeconds(10)));
        Assert.Equal(1, service.Replay.BufferedFrameCount);

        service.PrivacyOff();
        service.Preview.Publish(small, W, H);
        Assert.True(service.Replay.WaitForPendingEncodes(TimeSpan.FromSeconds(10)));
        Assert.Equal(0, service.Replay.BufferedFrameCount);
    }

    [Fact]
    public void Studio_ReusedPreviewBuffer_DoesNotChangeProgram()
    {
        using var studio = new StudioMode();
        studio.Enable();
        studio.StagePreviewFrame(SyntheticFrames.Solid(W, H, 1, 1, 1), W, H);
        studio.StagePreviewFrame(SyntheticFrames.Solid(W, H, 2, 2, 2), W, H);
        Assert.True(studio.Take(out _));
        studio.StagePreviewFrame(SyntheticFrames.Solid(W, H, 3, 3, 3), W, H);
        studio.StagePreviewFrame(SyntheticFrames.Solid(W, H, 4, 4, 4), W, H);

        var program = new byte[Bytes];
        Assert.True(studio.TryCopyProgramFrame(program, out _, out _));
        Assert.Equal(2, program[0]);
    }

    private static VideoFrameSample Sample(byte value) => new(W, H, 0, 0, SyntheticFrames.Solid(W, H, value, 0, 0));

    private static async Task<byte> ReadAsync(Stream client)
    {
        var buffer = new byte[Bytes];
        Assert.Equal(Bytes, await PipeTestIo.ReadExactAsync(client, buffer, PipeTestIo.DefaultReadTimeout));
        return buffer[0];
    }

    private static DeferredFrameReadback<FakeFrame> Source(
        BoundedSampleQueue<VideoFrameSample> queue, PrivacyGate privacy, CopyAccounting copies, Action? onRead = null) =>
        new(queue, privacy, copies, frame =>
        {
            onRead?.Invoke();
            return frame.Fail ? throw new InvalidOperationException("read failed") : Sample(frame.Value);
        });

    private sealed class FakeFrame(byte value, bool fail = false) : IDisposable
    {
        public byte Value { get; } = value;
        public bool Fail { get; } = fail;
        public bool Disposed { get; private set; }
        public void Dispose() => Disposed = true;
    }
}
