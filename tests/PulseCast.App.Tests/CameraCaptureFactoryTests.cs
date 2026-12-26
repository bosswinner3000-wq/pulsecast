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

        var device = SimulatedCameraDeviceEnumerator.CreateDemo()
            .Enumerate()
            .First();
        var mode = CameraCaptureMode.AutoPick(device.Modes);
        // Honest: may return null until soaked MF open is wired.
        var opened = factory.TryOpen(device, mode);
        if (opened is not null)
        {
            await opened.DisposeAsync();
        }
    }
}
