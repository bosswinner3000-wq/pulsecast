using PulseCast.App.Capture;
using PulseCast.App.Capture.Camera;
using PulseCast.Studio.Mvvm;

namespace PulseCast.Studio.ViewModels;

/// <summary>
/// Undo for the last removed source. It lasts only while the layout, the camera choice, the
/// other sources, and privacy stay as they were, so it can never bring back a camera the
/// user has since turned off or replaced.
/// </summary>
public sealed partial class SourcesViewModel
{
    private sealed record RemovedSource(PreviewLayer Layer, int Index, VerticalLayerPlacement? Placement,
        PreviewLayer[] Remaining, object Context);

    private RemovedSource? _removed;
    private RelayCommand? _undoRemove;
    private int _contextChanges;

    public bool CanUndoRemove => _removed is { } r && StillUndoable(r);
    public string RemovedText => _removed is { } r ? $"Removed {r.Layer.DisplayName}." : string.Empty;
    public RelayCommand UndoRemove => _undoRemove ??= new RelayCommand(RestoreRemoved, () => CanUndoRemove);

    private void ConnectUndo()
    {
        _service.Layouts.Changed += ForgetRemoved;
        Controller.CameraChosen += ForgetRemoved;
        Controller.PhoneChosen += _ => ForgetRemoved();
    }

    private void DisconnectUndo()
    {
        _service.Layouts.Changed -= ForgetRemoved;
        Controller.CameraChosen -= ForgetRemoved;
        _removed = null;
    }

    private void ForgetRemoved() => Interlocked.Increment(ref _contextChanges);

    private object UndoContext()
    {
        var layouts = _service.Layouts;
        return (Volatile.Read(ref _contextChanges), layouts.Current, layouts.PreferredWebcamId, layouts.CameraExplicitlyUnbound,
            layouts.OtherDeviceInSlot, Controller.ChosenCameraId, Controller.PhoneLayersExplicitlyUnbound,
            _service.PhoneCamera.IsRunning, _covered, _service.Preview.CoverEpoch);
    }

    private bool StillUndoable(RemovedSource r) =>
        !_disposed && Equals(r.Context, UndoContext()) && r.Remaining.SequenceEqual(_graph.Layers);

    private void RemoveSource(PreviewLayer layer)
    {
        var index = _graph.Layers.ToList().IndexOf(layer);
        _service.Vertical.TryGetPlacement(layer.Id, out var placement);
        _removed = null;
        if (!_graph.RemoveAndDeselect(layer.Id)) return;
        _service.Vertical.RemovePlacement(layer.Id);
        _removed = new RemovedSource(layer, index, placement, [.. _graph.Layers], UndoContext());
        Refresh();
    }

    private void RestoreRemoved()
    {
        if (_removed is not { } r || !StillUndoable(r)) return;
        _removed = null;
        var layer = r.Layer;
        var isDevice = CameraLayerBinder.KindForLayer(layer.Kind) is not null;
        if (isDevice)
        {
            // The same device and visibility return. A frame from before the removal does not.
            layer.ClearSource();
            layer.NoteBindingChanged();
        }

        if (r.Placement is not null) _service.Vertical.SetPlacement(layer.Id, r.Placement);
        _graph.Restore(layer, r.Index);
        if (layer.Kind == PreviewLayerKind.PhoneStub && layer.IsBoundToDevice) Controller.RefreshPhoneBindings();
        Refresh();
    }

    private void RefreshUndo()
    {
        if (_removed is { } r && !StillUndoable(r)) _removed = null;
        _undoRemove?.RaiseCanExecuteChanged();
    }
}
