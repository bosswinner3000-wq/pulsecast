using PulseCast.App.Capture.Camera;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Milestone 3.2: capture open path — sim works; Windows factory stays honest.</summary>
public class CameraCaptureFactoryTests
{
    [Fact]
    public async Task SimulatedFactory_OpensSolidFrameSource_ForDemoWebcam()
    {
        var device = SimulatedCameraDeviceEnumerator.CreateDemo()
            .Enumerate()
            .Single(d => d.Kind == CameraDeviceKind.Webcam);
        var mode = CameraCaptureMode.AutoPick(device.Modes);
        var factory = new SimulatedCameraCaptureSourceFactory();

        var source = factory.TryOpen(device, mode);
        Assert.NotNull(source);
        try
        {
            Assert.Equal("Logitech C920", source!.DisplayName);
            Assert.Equal(1920, source.Width);
            Assert.Equal(1080, source.Height);
            Assert.Contains("Simulated", factory.BackendDescription, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            await source!.DisposeAsync();
        }
    }

    [Fact]
    public async Task WindowsFactory_Describe_MentionsMediaFoundationOrWindowsMediaCapture()
    {
        var factory = new WindowsCameraCaptureSourceFactory();
        Assert.False(string.IsNullOrWhiteSpace(factory.BackendDescription));
        Assert.True(
            factory.BackendDescription.Contains("Media Foundation", StringComparison.OrdinalIgnoreCase)
            || factory.BackendDescription.Contains("Windows.Media.Capture", StringComparison.OrdinalIgnoreCase)
            || factory.BackendDescription.Contains("not Windows", StringComparison.OrdinalIgnoreCase));

        await Task.CompletedTask;
    }

    [Fact]
    public void SimBackendEnvironment_SelectsSimulatedFactoryOnWindows()
    {
        var previous = Environment.GetEnvironmentVariable("PULSECAST_CAMERA_BACKEND");
        try
        {
            Environment.SetEnvironmentVariable("PULSECAST_CAMERA_BACKEND", "sim");
            var factory = CameraDeviceServices.CreateDefaultCaptureFactory();
            Assert.IsType<SimulatedCameraCaptureSourceFactory>(factory);
        }
        finally
        {
            Environment.SetEnvironmentVariable("PULSECAST_CAMERA_BACKEND", previous);
        }
    }

    [Fact]
    public void WindowsFactory_UnopenableDevice_WrapsMfFailureInPlainCameraError()
    {
        var factory = new WindowsCameraCaptureSourceFactory();
        var device = new CameraDeviceInfo(
            "\\\\?\\pulsecast-not-a-real-camera#missing",
            "Missing camera",
            CameraDeviceKind.Webcam,
            IsUvcClassCompliant: true,
            Modes: new[] { new CameraCaptureMode(640, 480, 30, "YUY2") },
            VendorHonestyNote: string.Empty);

        var ex = Assert.Throws<InvalidOperationException>(() => factory.TryOpen(device, device.Modes[0]));
        // Windows may return E_ACCESSDENIED (0x80070005) or a not-found HRESULT for an unknown
        // symbolic link depending on the runner; factory must delegate to CameraCaptureError.
        var comError = Assert.IsType<System.Runtime.InteropServices.COMException>(ex.InnerException);
        Assert.Equal(CameraCaptureError.UserMessage(comError.HResult), ex.Message);
    }
}
