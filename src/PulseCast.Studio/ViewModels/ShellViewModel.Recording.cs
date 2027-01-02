using System.IO;
using PulseCast.App.Services;

namespace PulseCast.Studio.ViewModels;

/// <summary>Where recordings go.</summary>
public sealed partial class ShellViewModel
{
    private string _recordingSummary = string.Empty;
    private string? _recordedChoice;

    public string RecordingHint =>
        "Earlier recordings are never replaced. PulseCast adds the date and time to the name when needed.";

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
                return $"Recording file: {written[^1]} (part {written.Length})";
            }

            if (written.Length == 1) return $"Recording file: {written[0]}";
        }

        return LocalRecordingPaths.IsDefault(chosen) || (chosen.Length > 0 && File.Exists(chosen))
            ? $"Recording file: a new file each time in {Path.GetDirectoryName(chosen)}"
            : $"Recording file: {chosen}";
    }

    private void RefreshRecordingSummary()
    {
        var summary = Summary;
        if (summary == _recordingSummary) return;
        _recordingSummary = summary;
        Raise(nameof(Summary));
    }
}
