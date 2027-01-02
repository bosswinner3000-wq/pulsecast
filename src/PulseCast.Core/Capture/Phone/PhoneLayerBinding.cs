using PulseCast.App.Capture.Camera;

namespace PulseCast.App.Capture.Phone;

/// <summary>
/// Keeps phone layers honest across device refresh: unplug unbinds, and an
/// explicit CAMERA (none) does not silently re-bind the first listed phone.
/// </summary>
public static class PhoneLayerBinding
{
    public static void Refresh(
        PreviewLayerGraph graph,
        CameraDeviceHub hub,
        bool phoneLayersExplicitlyUnbound) =>
        Refresh(graph, hub, phoneLayersExplicitlyUnbound, null);

    internal static void Refresh(
        PreviewLayerGraph graph,
        CameraDeviceHub hub,
        bool phoneLayersExplicitlyUnbound,
        Func<string, bool>? awaitingSavedDevice)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(hub);

        foreach (var layer in graph.Layers)
        {
            if (layer.Kind != PreviewLayerKind.PhoneStub)
            {
                continue;
            }

            if (layer.IsBoundToDevice)
            {
                var bound = hub.FindById(layer.BoundDeviceId!);
                if (bound is null || bound.Kind != CameraDeviceKind.Phone)
                {
                    CameraLayerBinder.Unbind(layer);
                }

                continue;
            }

            if (!phoneLayersExplicitlyUnbound && awaitingSavedDevice?.Invoke(layer.Id) != true)
            {
                CameraLayerBinder.TryBindFromHub(layer, hub, CameraDeviceKind.Phone);
            }
        }

        graph.NotifyMutated();
    }
}
