namespace PulseCast.App.Capture.Camera;

/// <summary>Notifies when video capture devices arrive or leave (hot-plug).</summary>
public interface ICameraHotPlugWatcher : IDisposable
{
    event Action? DevicesChanged;

    void Start();
}
