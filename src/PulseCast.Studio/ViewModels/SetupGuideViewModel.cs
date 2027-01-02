using PulseCast.App.Capture;
using PulseCast.App.Services;
using PulseCast.Studio.Mvvm;

namespace PulseCast.Studio.ViewModels;

/// <summary>
/// Three-step setup guide. It never asks for or touches a stream key; choices apply on Finish.
/// </summary>
public sealed class SetupGuideViewModel : ObservableObject
{
    private static readonly string[] Titles = ["Where do you want to stream?", "What do you want to show?", "You are all set"];

    private readonly ShellViewModel _shell;
    private readonly Action<bool> _close;
    private int _step;
    private bool _open;
    private string _destination = OutputDestination.Twitch;
    private NamedLayoutCatalog.Entry _layout = NamedLayoutCatalog.Entries[0];
    private AudioEndpointChoice _microphone = AudioEndpointChoices.DefaultMicrophone;

    internal SetupGuideViewModel(ShellViewModel shell, Action<bool> close)
    {
        _shell = shell;
        _close = close;
        Next = new RelayCommand(() =>
        {
            if (_step < Titles.Length - 1) Go(_step + 1);
            else Close(true);
        });
        Back = new RelayCommand(() => Go(_step - 1), () => _step > 0);
        Skip = new RelayCommand(() => Close(false));
        // Finishing switches to screen capture, so picking works here even from the test pattern.
        PickScreen = RelayCommand.Async(async () =>
        {
            var pick = shell.PickScreenAsync();
            PickScreen!.RaiseCanExecuteChanged();
            try { await pick; }
            finally { PickScreen.RaiseCanExecuteChanged(); }
        }, () => shell.IsEditing && !shell.IsPicking);
        shell.PropertyChanged += (_, e) =>
        {
            if (_open && e.PropertyName is nameof(ShellViewModel.Microphones))
            {
                Raise(nameof(Microphones));
                Raise(nameof(Microphone));
            }
        };
    }

    public RelayCommand Next { get; }
    public RelayCommand Back { get; }
    public RelayCommand Skip { get; }
    public RelayCommand PickScreen { get; }
    public ShellViewModel Shell => _shell;

    public bool IsOpen => _open;
    public bool IsDestinationStep => _step == 0;
    public bool IsSourceStep => _step == 1;
    public bool IsDoneStep => _step == 2;
    public bool CanGoBack => _step > 0;
    public string StepText => $"Step {_step + 1} of {Titles.Length}";
    public string Title => Titles[_step];
    public string NextLabel => IsDoneStep ? "Finish" : "Next";

    public IReadOnlyList<string> Destinations { get; private set; } = [];
    public IReadOnlyList<NamedLayoutCatalog.Entry> Layouts => NamedLayoutCatalog.Entries;
    public IReadOnlyList<AudioEndpointChoice> Microphones => _shell.Microphones;

    public string Destination
    {
        get => _destination;
        set { if (value is not null) Set(ref _destination, value); }
    }

    public NamedLayoutCatalog.Entry Layout
    {
        get => _layout;
        set { if (value is not null && Set(ref _layout, value)) Raise(nameof(ScreenNote)); }
    }

    public AudioEndpointChoice Microphone
    {
        get => Microphones.FirstOrDefault(m => m.Id == _microphone.Id) ?? Microphones[0];
        set { if (value is not null) Set(ref _microphone, value); }
    }

    public string ScreenNote => _layout.Kind == NamedLayoutKind.Camera
        ? "PulseCast also needs a screen or window chosen before you start. You can do that later."
        : "Choose a screen or window now, or do it later.";

    public string DoneText => OutputDestination.IsRecordOnly(_destination)
        ? "Click Start recording when you are ready. PulseCast handles the rest."
        : OutputSettingsRules.IsWhip(_destination) ? "Paste the server address on the main window, then click Go live."
        : _destination == OutputDestination.CustomRtmp ? "Paste the server address and stream key from your platform on the main window, then click Go live. Your key is saved on this PC only if you turn on Remember my key."
        : $"Paste your stream key on the main window, then click Go live when you are ready to stream on {(_destination is OutputDestination.Twitch or OutputDestination.YouTube ? _destination : "your platform")}. Your key is saved on this PC only if you turn on Remember my key.";

    internal void Open(bool firstRun)
    {
        var simple = new List<string> { OutputDestination.Twitch, OutputDestination.YouTube, OutputDestination.CustomRtmp, OutputDestination.RecordToThisPc };
        var current = _shell.Destination;
        // A returning user keeps whatever destination they already use.
        if (!simple.Contains(current) && !(firstRun && current == OutputDestination.LocalTest && _shell.StreamKey.Length == 0)) simple.Add(current);
        Destinations = simple;
        _destination = simple.Contains(current) ? current : simple[0];
        _layout = _shell.SourcePanel.Layout;
        _microphone = _shell.Microphone;
        _open = true;
        Go(0);
    }

    private void Go(int step)
    {
        _step = step;
        Raise(string.Empty);
        Back.RaiseCanExecuteChanged();
        PickScreen.RaiseCanExecuteChanged();
    }

    private void Close(bool finish)
    {
        if (!_open) return;
        _open = false;
        Raise(nameof(IsOpen));
        _close(finish);
    }
}
