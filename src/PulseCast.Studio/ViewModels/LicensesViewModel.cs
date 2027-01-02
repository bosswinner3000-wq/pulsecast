using PulseCast.Studio.Mvvm;

namespace PulseCast.Studio.ViewModels;

public sealed record LicenseEntry(string Title, string Text)
{
    public override string ToString() => Title;
}

public sealed record LicenseSet(string Summary, string? SourceUrl, IReadOnlyList<LicenseEntry> Entries);

/// <summary>Open-source notices. The entry point stays hidden when this build has none.</summary>
public sealed class LicensesViewModel : ObservableObject
{
    private readonly Lazy<LicenseSet?> _set;
    private readonly Func<Uri, bool> _open;
    private LicenseEntry? _selected;
    private string _message = string.Empty;

    internal LicensesViewModel(Func<LicenseSet?> load, Func<Uri, bool> open)
    {
        _set = new Lazy<LicenseSet?>(() =>
        {
            var set = load();
            _selected = set?.Entries.FirstOrDefault();
            return set;
        });
        _open = open;
        OpenSource = new RelayCommand(() =>
        {
            Message = SourceUri is { } uri && _open(uri) ? string.Empty : "Could not open your browser. Copy the address above.";
        }, () => SourceUri is not null);
    }

    public RelayCommand OpenSource { get; }
    public bool IsAvailable => _set.Value is { Entries.Count: > 0 };
    public string Summary => _set.Value?.Summary ?? string.Empty;
    public IReadOnlyList<LicenseEntry> Entries => _set.Value?.Entries ?? [];
    public bool HasSource => SourceUri is not null;
    public string Text => Selected?.Text ?? string.Empty;

    public LicenseEntry? Selected
    {
        get { _ = _set.Value; return _selected; }
        set { if (value is not null && Set(ref _selected, value)) Raise(nameof(Text)); }
    }

    public string Message
    {
        get => _message;
        private set => Set(ref _message, value);
    }

    private Uri? SourceUri =>
        Uri.TryCreate(_set.Value?.SourceUrl, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps ? uri : null;
}

internal static class LicenseSource
{
    public static LicenseSet? Load()
    {
#if PULSECAST_LICENSES
        var catalog = PulseCast.App.Services.ThirdPartyLicenses.Load();
        return new LicenseSet(catalog.Summary, catalog.SourceUrl,
            catalog.Notices.Select(n => new LicenseEntry(n.Title, n.DisplayText)).ToList());
#else
        return null;
#endif
    }
}
