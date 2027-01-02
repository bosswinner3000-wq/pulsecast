using PulseCast.App.Capture;
using PulseCast.App.Capture.Camera;
using PulseCast.Studio.Mvvm;

namespace PulseCast.Studio.ViewModels;

/// <summary>Retrying a camera that failed or went missing.</summary>
public sealed partial class SourcesViewModel
{
    private RelayCommand? _retryCamera;
    private bool _retryingCamera;

    internal static bool HasCameraIssue(PreviewLayer layer) =>
        CameraLayerBinder.KindForLayer(layer.Kind) is not null && layer.IsBoundToDevice && layer.CaptureIssue is { Length: > 0 };

    internal Task CameraRetry { get; private set; } = Task.CompletedTask;

    public RelayCommand RetryCamera => _retryCamera ??= new RelayCommand(() => CameraRetry = RetryCameraAsync());

    public bool CanRetryCamera
    {
        get
        {
            if (_graph.Selected is not { Visible: true } layer || CameraRetryBlocked) return false;
            if (layer.Kind == PreviewLayerKind.PhoneStub && (IsPhoneRunning || HasPhoneError)) return false;
            return HasCameraIssue(layer) || AwaitsChosenCamera(layer);
        }
    }

    private bool CameraRetryBlocked => _disposed || _covered || _service.Studio.IsPrivacyCoverVisible;

    /// <summary>The layout leaves its camera slot empty while the chosen camera is unplugged.</summary>
    private bool AwaitsChosenCamera(PreviewLayer layer) =>
        layer.Kind == PreviewLayerKind.CameraStub && !layer.IsBoundToDevice
        && _service.Layouts.Current is NamedLayoutKind.ScreenAndCamera or NamedLayoutKind.Camera
        && _service.Layouts.HoldsChosenCamera
        && _service.Layouts.PreferredWebcamId is { } id && _service.Cameras.FindById(id) is null;

    /// <summary>
    /// Looks for devices again, as plugging one in does. That reopens failed cameras and
    /// never picks a device itself, so a missing chosen camera is still waited for.
    /// </summary>
    private async Task RetryCameraAsync()
    {
        if (_retryingCamera || !CanRetryCamera) return;
        _retryingCamera = true;
        try
        {
            await Task.Run(() =>
            {
                if (CameraRetryBlocked) return;
                try { _service.Cameras.Refresh(); }
                catch (Exception ex) when (ex is not OutOfMemoryException) { /* the earlier issue stays */ }
            });
        }
        finally
        {
            _retryingCamera = false;
        }

        if (_disposed) return;
        RefreshCameras();
        Refresh();
    }

    internal static string CameraIssue(string issue) => issue switch
    {
        "Camera not found. Reconnect it, then refresh the camera list and choose it again." =>
            "Camera not found. Reconnect it, then click Try again.",
        "Camera could not be opened. Choose it again or try another camera." =>
            "Camera could not be opened. Choose another camera or click Try again.",
        _ when issue.EndsWith(", then retry.", StringComparison.Ordinal) => issue[..^"retry.".Length] + "click Try again.",
        _ => issue
    };
}
