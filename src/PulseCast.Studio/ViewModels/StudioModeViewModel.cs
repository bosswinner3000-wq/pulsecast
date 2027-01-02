using PulseCast.App.Capture;
using PulseCast.App.Services;
using PulseCast.Studio.Mvvm;

namespace PulseCast.Studio.ViewModels;

/// <summary>
/// The layout waiting in studio mode. The engine stages a layout name and has no second
/// composed picture, so the view draws a simple diagram of that layout.
/// </summary>
public sealed class StudioModeViewModel : ObservableObject
{
    private readonly StreamService _service;
    private readonly CameraLayoutController _layouts;
    private readonly Func<bool> _hidden;

    internal StudioModeViewModel(StreamService service, CameraLayoutController layouts, Func<bool> hidden)
    {
        _service = service;
        _layouts = layouts;
        _hidden = hidden;
    }

    public IReadOnlyList<NamedLayoutCatalog.Entry> Layouts => NamedLayoutCatalog.Entries;

    internal NamedLayoutCatalog.Entry? Staged
    {
        get
        {
            // Live frames also fill the studio slot, so only a layout name counts as staged.
            var look = _service.Studio.PreviewLook;
            return look is not null && look.StartsWith(CameraLayoutController.LayoutLookPrefix, StringComparison.Ordinal)
                ? Layouts.FirstOrDefault(e => e.DisplayName == look[CameraLayoutController.LayoutLookPrefix.Length..])
                : null;
        }
    }

    public NamedLayoutCatalog.Entry? Next
    {
        get => Staged;
        set { if (value is not null && value != Staged) Stage(value); }
    }

    public bool CanChoose => !_hidden();
    public bool HasNext => !_hidden() && Staged is not null;
    public bool ShowsScreen => HasNext && Staged!.Kind != NamedLayoutKind.Camera;
    public bool ShowsCamera => HasNext && Staged!.Kind != NamedLayoutKind.Screen;
    public bool CameraFills => HasNext && Staged!.Kind == NamedLayoutKind.Camera;
    public string DiagramName => Staged is { } next ? $"Diagram of the {next.DisplayName} layout" : "Nothing is up next";
    public string Message => _hidden() ? "Everything is hidden" : Staged is null ? "Choose the next layout" : string.Empty;

    internal void Stage(NamedLayoutCatalog.Entry entry)
    {
        if (_hidden())
        {
            Refresh();
            return;
        }

        _layouts.ChooseLayout(entry, studioModeOn: true);
        Refresh();
    }

    internal void Refresh()
    {
        foreach (var name in new[] { nameof(Next), nameof(CanChoose), nameof(HasNext), nameof(ShowsScreen), nameof(ShowsCamera), nameof(CameraFills), nameof(DiagramName), nameof(Message) })
        {
            Raise(name);
        }

        Changed?.Invoke();
    }

    internal event Action? Changed;
}
