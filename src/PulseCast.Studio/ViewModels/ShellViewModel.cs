using PulseCast.Studio.Mvvm;

namespace PulseCast.Studio.ViewModels;

/// <summary>State for the main window shell. Engine features arrive in later slices.</summary>
public sealed class ShellViewModel : ObservableObject
{
    public const string HideEverythingLabel = "Hide everything";
    public const string ShowThisNowLabel = "Show this now";

    private bool _isLightTheme;
    private bool _isSourcesOpen = true;
    private bool _isDestinationOpen = true;
    private bool _isSettingsOpen;
    private bool _isAdvancedOpen;
    private bool _isStudioModeOn;
    private bool _isReplayOn;
    private string _status = "This is an early build of the new window. Streaming is not connected yet.";

    public ShellViewModel()
    {
        ToggleTheme = new RelayCommand(() => IsLightTheme = !IsLightTheme);
        ToggleSources = new RelayCommand(() => IsSourcesOpen = !IsSourcesOpen);
        ToggleDestination = new RelayCommand(() => IsDestinationOpen = !IsDestinationOpen);
        OpenSettings = new RelayCommand(() => IsSettingsOpen = true);
        CloseSettings = new RelayCommand(() => IsSettingsOpen = false);

        var notConnected = new RelayCommand(() => { }, () => false);
        GoLive = notConnected;
        HideEverything = notConnected;
        ShowThisNow = notConnected;
        SaveReplay = notConnected;
        OpenSetupGuide = notConnected;
        OpenRemote = notConnected;
        EditSources = notConnected;
        ToggleMute = notConnected;
    }

    public RelayCommand ToggleTheme { get; }
    public RelayCommand ToggleSources { get; }
    public RelayCommand ToggleDestination { get; }
    public RelayCommand OpenSettings { get; }
    public RelayCommand CloseSettings { get; }
    public RelayCommand GoLive { get; }
    public RelayCommand HideEverything { get; }
    public RelayCommand ShowThisNow { get; }
    public RelayCommand SaveReplay { get; }
    public RelayCommand OpenSetupGuide { get; }
    public RelayCommand OpenRemote { get; }
    public RelayCommand EditSources { get; }
    public RelayCommand ToggleMute { get; }

    public bool AreFeaturesConnected => false;

    public IReadOnlyList<string> Layouts { get; } = ["Screen only", "Screen and camera", "Camera only"];
    public IReadOnlyList<string> Sources { get; } = ["Your screen"];
    public IReadOnlyList<string> Destinations { get; } = ["Twitch", "YouTube", "Custom", "Record to this PC"];
    public IReadOnlyList<string> Qualities { get; } = ["Auto", "1080p", "720p", "480p"];
    public IReadOnlyList<MixerStrip> MixerStrips { get; } = [new("Microphone"), new("Computer sound")];

    public string Status
    {
        get => _status;
        set => Set(ref _status, value);
    }

    public bool IsLightTheme
    {
        get => _isLightTheme;
        set { if (Set(ref _isLightTheme, value)) Raise(nameof(ThemeToggleLabel)); }
    }

    public string ThemeToggleLabel => IsLightTheme ? "Dark theme" : "Light theme";

    public bool IsSourcesOpen
    {
        get => _isSourcesOpen;
        set
        {
            if (Set(ref _isSourcesOpen, value))
            {
                Raise(nameof(SourcesToggleGlyph));
                Raise(nameof(SourcesToggleName));
            }
        }
    }

    public string SourcesToggleGlyph => IsSourcesOpen ? "‹" : "›";
    public string SourcesToggleName => IsSourcesOpen ? "Collapse sources panel" : "Expand sources panel";

    public bool IsDestinationOpen
    {
        get => _isDestinationOpen;
        set
        {
            if (Set(ref _isDestinationOpen, value))
            {
                Raise(nameof(DestinationToggleGlyph));
                Raise(nameof(DestinationToggleName));
            }
        }
    }

    public string DestinationToggleGlyph => IsDestinationOpen ? "›" : "‹";
    public string DestinationToggleName => IsDestinationOpen ? "Collapse streaming panel" : "Expand streaming panel";

    public bool IsSettingsOpen
    {
        get => _isSettingsOpen;
        set { if (Set(ref _isSettingsOpen, value)) Raise(nameof(IsShellEnabled)); }
    }

    public bool IsShellEnabled => !IsSettingsOpen;

    public bool IsAdvancedOpen
    {
        get => _isAdvancedOpen;
        set { if (Set(ref _isAdvancedOpen, value)) Raise(nameof(IsAdvancedClosed)); }
    }

    public bool IsAdvancedClosed => !IsAdvancedOpen;

    public bool IsStudioModeOn
    {
        get => _isStudioModeOn;
        set => Set(ref _isStudioModeOn, value);
    }

    public bool IsReplayOn
    {
        get => _isReplayOn;
        set => Set(ref _isReplayOn, value);
    }
}

public sealed record MixerStrip(string Name)
{
    public string VolumeName => $"{Name} volume";
    public string MuteName => $"Mute {Name.ToLowerInvariant()}";
}
