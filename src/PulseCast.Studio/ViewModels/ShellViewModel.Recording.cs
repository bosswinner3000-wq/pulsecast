using System.IO;
using PulseCast.App.Services;
using PulseCast.Studio.Mvvm;
using PulseCast.Studio.Views;

namespace PulseCast.Studio.ViewModels;

/// <summary>Where recordings go.</summary>
public sealed partial class ShellViewModel
{
    private string _recordingSummary = string.Empty;
    private string? _recordedChoice;
    private RelayCommand? _changeFolder;
    private RelayCommand? _openFolder;

    internal IRecordingFolders RecordingFolders { get; set; } = new FolderPicker();

    public string RecordingHint =>
        "Earlier recordings are never replaced. PulseCast adds the date and time to the name when needed.";

    public bool HasRecordingSummary => OutputSettingsRules.RecordsLocally(Destination, SaveCopy);
    public string RecordingLine => HasRecordingSummary ? RecordingSummary() : string.Empty;
    public string AlsoLine => !HasAlso ? string.Empty
        : NeedsAlsoDetails ? $"Also sending a vertical version to {AlsoSendTo}." : "Also recording a vertical version to this PC.";
    public bool HasRecordingFolder => HasRecordingSummary || VerticalRecording.IsSelected(AlsoSendTo);

    public RelayCommand ChangeRecordingFolder => _changeFolder ??= new RelayCommand(ChangeFolder, () => _editing);
    public RelayCommand OpenRecordingFolder => _openFolder ??= new RelayCommand(OpenFolder);

    private string RecordingFolder => VerticalRecording.FolderFor(RecordingPath);

    private void ChangeFolder()
    {
        if (RecordingFolders.Pick(RecordingFolder) is not { Length: > 0 } folder || _closed || !_editing) return;
        var name = Path.GetFileName(RecordingPath.Trim());
        if (!name.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            name = Path.GetFileName(LocalRecordingPaths.DefaultRecordingPath());
        RecordingPath = Path.Combine(folder, name);
        SaveSettings();
    }

    private void OpenFolder()
    {
        var folder = RecordingFolder;
        if (!Directory.Exists(folder)) ShowNotice("Your recordings folder will be created when you start recording.");
        else if (!RecordingFolders.Open(folder)) ShowNotice("Could not open your recordings folder.");
    }

    private static string NameFirst(string path, string note = "")
    {
        var name = Path.GetFileName(path);
        var folder = Path.GetDirectoryName(path);
        return name.Length == 0 || string.IsNullOrEmpty(folder)
            ? $"Recording file: {path}{note}"
            : $"Recording file: {name}{note} in {folder}";
    }

    private string RecordingSummary()
    {
        var chosen = RecordingPath.Trim();
        var launched = _service.RecordingPaths;
        if (IsRunning) _recordedChoice = chosen;
        if (chosen == _recordedChoice && launched.Count > 0)
        {
            // FFmpeg may not have created the newest file yet.
            var written = launched
                .Where((path, i) => File.Exists(path) || (IsRunning && i == launched.Count - 1))
                .ToArray();
            if (written.Length > 1)
            {
                return NameFirst(written[^1], $" (part {written.Length})");
            }

            if (written.Length == 1) return NameFirst(written[0]);
        }

        return LocalRecordingPaths.IsDefault(chosen) || (chosen.Length > 0 && File.Exists(chosen))
            ? $"Recording file: a new file each time in {Path.GetDirectoryName(chosen)}"
            : NameFirst(chosen);
    }

    private void ConnectRecordingSummary() => PropertyChanged += (_, e) =>
    {
        if (e.PropertyName == nameof(Summary))
            RaiseAll(nameof(RecordingLine), nameof(HasRecordingSummary), nameof(AlsoLine), nameof(HasRecordingFolder));
        else if (e.PropertyName == nameof(IsEditing)) _changeFolder?.RaiseCanExecuteChanged();
    };

    private void RefreshRecordingSummary()
    {
        var summary = Summary;
        if (summary == _recordingSummary) return;
        _recordingSummary = summary;
        Raise(nameof(Summary));
    }
}
