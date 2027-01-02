using System.Runtime.InteropServices;
using PulseCast.App.Capture;
using PulseCast.App.Capture.Camera;
using Xunit;

namespace PulseCast.App.Tests;

public class MediaFoundationCameraTests
{
    [Fact]
    public void Bgra32Copy_RemovesPositiveRowPaddingAndForcesOpaqueAlpha()
    {
        var source = new byte[]
        {
            1, 2, 3, 0, 4, 5, 6, 0, 99, 99, 99, 99,
            7, 8, 9, 0, 10, 11, 12, 0, 88, 88, 88, 88
        };
        var pin = GCHandle.Alloc(source, GCHandleType.Pinned);
        try
        {
            var frame = MediaFoundationFrameConverter.CopyBgra32(
                pin.AddrOfPinnedObject(), source.Length, stride: 12, width: 2, height: 2);

            Assert.Equal(new byte[]
            {
                1, 2, 3, 255, 4, 5, 6, 255,
                7, 8, 9, 255, 10, 11, 12, 255
            }, frame);
        }
        finally
        {
            pin.Free();
        }
    }

    [Fact]
    public void Bgra32Copy_FlipsBottomUpRowsWhenStrideIsNegative()
    {
        var source = new byte[]
        {
            7, 8, 9, 0, 10, 11, 12, 0, 88, 88, 88, 88,
            1, 2, 3, 0, 4, 5, 6, 0, 99, 99, 99, 99
        };
        var pin = GCHandle.Alloc(source, GCHandleType.Pinned);
        try
        {
            var frame = MediaFoundationFrameConverter.CopyBgra32(
                pin.AddrOfPinnedObject(), source.Length, stride: -12, width: 2, height: 2);

            Assert.Equal(new byte[]
            {
                1, 2, 3, 255, 4, 5, 6, 255,
                7, 8, 9, 255, 10, 11, 12, 255
            }, frame);
        }
        finally
        {
            pin.Free();
        }
    }

    [Fact]
    public void Bgra32Copy_RejectsABufferTooShortForTheReportedFrame()
    {
        var source = new byte[15];
        var pin = GCHandle.Alloc(source, GCHandleType.Pinned);
        try
        {
            Assert.Throws<ArgumentException>(() => MediaFoundationFrameConverter.CopyBgra32(
                pin.AddrOfPinnedObject(), source.Length, stride: 8, width: 2, height: 2));
        }
        finally
        {
            pin.Free();
        }
    }

    [Fact]
    public void NativeModeQuery_TreatsOnlyNoMoreTypesAsTheEndOfTheList()
    {
        Assert.Equal(unchecked((int)0xC00D36B3), MediaFoundationInterop.NoMoreTypes);
    }

    [Fact]
    public void DefaultStride_MatchesTheWindowsSdkGuid()
    {
        Assert.Equal(
            new Guid("644B4E48-1E02-4516-B0EB-C01CA9D49AC6"),
            MediaFoundationInterop.DefaultStride);
    }

    [Fact]
    public void NativeFrameRate_PreservesTheDeviceRatioForCaptureRequests()
    {
        var mode = MediaFoundationDevice.CreateMode(
            1920,
            1080,
            rateNumerator: 30000,
            rateDenominator: 1001,
            MediaFoundationInterop.VideoFormatRgb32);

        Assert.Equal(30, mode.FramesPerSecond);
        Assert.Equal(30000u, mode.FrameRateNumerator);
        Assert.Equal(1001u, mode.FrameRateDenominator);
        Assert.Equal("1080p · 30 fps", mode.DisplayLabel);
        Assert.NotEqual(
            mode.IdentityKey,
            MediaFoundationDevice.CreateMode(1920, 1080, 30, 1, MediaFoundationInterop.VideoFormatRgb32).IdentityKey);
    }

    [Fact]
    public async Task SimulatedStopAsync_DoesNotRaiseSourceClosed()
    {
        var device = new CameraDeviceInfo(
            "sim-small-cam",
            "Acme UVC",
            CameraDeviceKind.Webcam,
            IsUvcClassCompliant: true,
            Modes: new[] { new CameraCaptureMode(8, 8, 30, "YUY2") },
            VendorHonestyNote: string.Empty);
        await using var source = new SimulatedCameraCaptureSource(device, device.Modes[0]);
        using var queue = new BoundedSampleQueue<VideoFrameSample>(2);
        var closed = 0;
        source.SourceClosed += () => closed++;

        await source.StartAsync(queue, new PrivacyGate(), new CopyAccounting(), CancellationToken.None);
        await source.StopAsync();

        Assert.True(source.IsClosed);
        Assert.Equal(0, closed);

        source.CloseSource();
        Assert.Equal(0, closed);
    }

    [Fact]
    public async Task EnumerationTimeout_ClearsBlockedStateWhenTheWorkerFinishes()
    {
        var blockedField = typeof(WindowsCameraDeviceEnumerator).GetField(
            "_mfStuck",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        blockedField.SetValue(null, 0);

        try
        {
            var timedOut = Task.Run(() => Assert.Throws<TimeoutException>(() =>
                WindowsCameraDeviceEnumerator.RunBounded(
                    () =>
                    {
                        entered.TrySetResult();
                        release.Task.GetAwaiter().GetResult();
                        return Array.Empty<CameraDeviceInfo>();
                    },
                    TimeSpan.FromMilliseconds(20))));

            await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
            await timedOut.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Equal(1, blockedField.GetValue(null));

            release.TrySetResult();
            var deadline = DateTime.UtcNow.AddSeconds(2);
            while (DateTime.UtcNow < deadline && !Equals(blockedField.GetValue(null), 0))
            {
                await Task.Delay(10);
            }

            Assert.Equal(0, blockedField.GetValue(null));
        }
        finally
        {
            release.TrySetResult();
            blockedField.SetValue(null, 0);
        }
    }

    [Fact(Timeout = 15000)]
    public async Task SimulatedCameraAdmission_DoesNotCountAsPublishedOutput()
    {
        var device = new CameraDeviceInfo(
            "sim-small-cam",
            "Acme UVC",
            CameraDeviceKind.Webcam,
            IsUvcClassCompliant: true,
            Modes: new[] { new CameraCaptureMode(8, 8, 30, "YUY2") },
            VendorHonestyNote: string.Empty);
        await using var source = new SimulatedCameraCaptureSource(device, device.Modes[0]);
        using var queue = new BoundedSampleQueue<VideoFrameSample>(2);
        var copies = new CopyAccounting();

        await source.StartAsync(queue, new PrivacyGate(), copies, CancellationToken.None);
        var deadline = DateTime.UtcNow.AddSeconds(2);
        while (DateTime.UtcNow < deadline && queue.Count == 0)
        {
            await Task.Delay(10);
        }

        Assert.True(queue.Count > 0);
        Assert.Equal(0, copies.VideoFramesPublished);
        await source.StopAsync();
    }

    [Theory]
    [InlineData(unchecked((int)0x80070005), "Windows privacy settings")]
    [InlineData(unchecked((int)0x80070020), "another app")]
    [InlineData(unchecked((int)0x800700AA), "another app")]
    [InlineData(unchecked((int)0x80070002), "not found")]
    [InlineData(unchecked((int)0x80070490), "not found")]
    [InlineData(unchecked((int)0xC00D36E6), "not found")]
    [InlineData(unchecked((int)0xC00D3704), "disconnected")]
    [InlineData(unchecked((int)0xC00D3EA2), "disconnected")]
    [InlineData(unchecked((int)0xC00D3EA3), "disconnected")]
    public void CaptureError_MapsCommonHResultsToPlainNextSteps(int hresult, string expected)
    {
        Assert.Contains(expected, CameraCaptureError.UserMessage(hresult), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Bgra32Copy_UsesASingleBlockCopyWhenStrideMatchesRowBytes()
    {
        var source = new byte[]
        {
            1, 2, 3, 0, 4, 5, 6, 0,
            7, 8, 9, 0, 10, 11, 12, 0
        };
        var pin = GCHandle.Alloc(source, GCHandleType.Pinned);
        try
        {
            var frame = MediaFoundationFrameConverter.CopyBgra32(
                pin.AddrOfPinnedObject(), source.Length, stride: 8, width: 2, height: 2);

            Assert.Equal(new byte[]
            {
                1, 2, 3, 255, 4, 5, 6, 255,
                7, 8, 9, 255, 10, 11, 12, 255
            }, frame);
        }
        finally
        {
            pin.Free();
        }
    }

    [Fact]
    public void Bgra32Copy_ReusesAFrameBufferAfterTheSampleIsDisposed()
    {
        var source = new byte[16];
        var pin = GCHandle.Alloc(source, GCHandleType.Pinned);
        try
        {
            var pool = new CameraFrameBufferPool();
            var first = MediaFoundationFrameConverter.CopyBgra32(pin.AddrOfPinnedObject(), 16, 8, 2, 2, pool);
            var sample = new VideoFrameSample(2, 2, 0, 1, first);
            sample.ReleaseOnDispose(pool.Return);

            var whileHeld = MediaFoundationFrameConverter.CopyBgra32(pin.AddrOfPinnedObject(), 16, 8, 2, 2, pool);
            Assert.NotSame(first, whileHeld);

            sample.Dispose();
            var reused = MediaFoundationFrameConverter.CopyBgra32(pin.AddrOfPinnedObject(), 16, 8, 2, 2, pool);
            Assert.Same(first, reused);
            Assert.Equal(255, reused[3]);
        }
        finally
        {
            pin.Free();
        }
    }

    [Fact]
    public void MediaFoundationRefCount_PairsStartupWithShutdown()
    {
        var starts = 0;
        var stops = 0;
        var runtime = new MediaFoundationRefCount(() => { starts++; return 0; }, () => { stops++; return 0; });

        runtime.AddRef();
        runtime.AddRef();
        runtime.Release();
        Assert.Equal(1, starts);
        Assert.Equal(0, stops);

        runtime.Release();
        runtime.Release();
        Assert.Equal(1, stops);
    }

    [Fact]
    public void MediaFoundationRefCount_DoesNotCountAFailedStartup()
    {
        var starts = 0;
        var runtime = new MediaFoundationRefCount(
            () => ++starts == 1 ? unchecked((int)0x80004005) : 0,
            () => 0);

        Assert.Throws<COMException>(runtime.AddRef);
        runtime.AddRef();
        Assert.Equal(2, starts);
    }

    [Fact(Timeout = 15000)]
    public async Task ReaderTeardown_ReleasesImmediatelyAfterACompletedFlush()
    {
        var shutdowns = 0;
        var releases = 0;

        var released = await CameraReaderTeardown.RunAsync(
            Task.CompletedTask, TimeSpan.FromSeconds(2), () => shutdowns++, () => releases++);

        Assert.True(released.IsCompleted);
        Assert.Equal(0, shutdowns);
        Assert.Equal(1, releases);
    }

    [Fact(Timeout = 15000)]
    public async Task ReaderTeardown_DefersReleaseWhenFlushTimesOut()
    {
        var flushed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var shutdowns = 0;
        var releases = 0;

        var released = await CameraReaderTeardown.RunAsync(
            flushed.Task,
            TimeSpan.FromMilliseconds(500),
            () => shutdowns++,
            () => Interlocked.Increment(ref releases));

        Assert.Equal(1, shutdowns);
        Assert.Equal(0, Volatile.Read(ref releases));

        flushed.SetResult();
        await released.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(1, Volatile.Read(ref releases));
    }
}
