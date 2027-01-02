using System.Globalization;
using PulseCast.App.Models;
using PulseCast.App.Services;
using PulseCast.Studio.Mvvm;

namespace PulseCast.Studio.ViewModels;

public sealed class HotkeyRow : ObservableObject
{
    private readonly Action _changed;
    private string _text;

    internal HotkeyRow(string label, string text, Action changed)
    {
        Label = label;
        _text = text;
        _changed = changed;
    }

    public string Label { get; }
    public string AccessibleName => $"{Label} shortcut";

    public string Text
    {
        get => _text;
        set { if (Set(ref _text, value ?? string.Empty)) _changed(); }
    }

    internal void Reset(string text) => Set(ref _text, text, nameof(Text));
}

/// <summary>
/// Replay length and keyboard shortcuts. Typed text is a draft until <see cref="Commit"/>, so a
/// valid prefix of an entry ("C" of "Ctrl+C") never applies. Only valid values reach the engine and settings.
/// </summary>
public sealed class AdvancedViewModel : ObservableObject
{
    internal const string ReplayRange = "Enter a number from 5 to 300.";

    private readonly Action _changed;
    private string _replayText;
    private string _replayError = string.Empty;
    private string _hotkeyError = string.Empty;
    private bool _replayDirty;
    private bool _hotkeysDirty;

    internal AdvancedViewModel(StreamConfig loaded, Action changed)
    {
        _changed = changed;
        ReplaySeconds = loaded.ReplayBufferSeconds;
        _replayText = ReplaySeconds.ToString(CultureInfo.InvariantCulture);
        Hotkeys =
        [
            new("Go live", loaded.HotkeyGoLive, HotkeysEdited),
            new("Stop", loaded.HotkeyStop, HotkeysEdited),
            new("Mute microphone", loaded.HotkeyMute, HotkeysEdited),
            new("Next layout", loaded.HotkeyLayoutSwitch, HotkeysEdited),
            new("Save replay", loaded.HotkeySaveReplay, HotkeysEdited),
            new(ShellViewModel.ShowThisNowLabel, loaded.HotkeyTake, HotkeysEdited)
        ];
        ActiveHotkeys = Typed();
        if (!StudioHotkeys.TryValidateSet(ActiveHotkeys, out var error))
        {
            // Saved values from an older build can be invalid. Fall back so Go live still works.
            ActiveHotkeys = StudioHotkeys.CreateDefaults();
            _hotkeyError = Explain(error);
        }

        ResetHotkeys = new RelayCommand(() =>
        {
            var d = StudioHotkeys.CreateDefaults();
            string[] values = [d.GoLive, d.Stop, d.Mute, d.LayoutSwitch, d.SaveReplay, d.Take];
            for (var i = 0; i < values.Length; i++) Hotkeys[i].Reset(values[i]);
            HotkeysEdited();
            Commit();
        });
    }

    public IReadOnlyList<HotkeyRow> Hotkeys { get; }
    public RelayCommand ResetHotkeys { get; }
    internal int ReplaySeconds { get; private set; }
    internal StudioHotkeys ActiveHotkeys { get; private set; }

    public string ReplaySecondsText
    {
        get => _replayText;
        set { if (Set(ref _replayText, value ?? string.Empty)) _replayDirty = true; }
    }

    /// <summary>Applies finished entries. Call when a field loses focus, on Enter, and before settings are used.</summary>
    internal void Commit()
    {
        if (_replayDirty)
        {
            _replayDirty = false;
            ApplyReplay();
        }

        if (_hotkeysDirty)
        {
            _hotkeysDirty = false;
            ApplyHotkeys();
        }
    }

    private void HotkeysEdited() => _hotkeysDirty = true;

    private void ApplyReplay()
    {
        var ok = int.TryParse(_replayText.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
                 && seconds is >= ReplayBuffer.MinSeconds and <= ReplayBuffer.MaxSeconds;
        ReplayError = ok ? string.Empty : $"{ReplayRange} Replay stays at {ReplaySeconds} seconds.";
        if (!ok) return;
        ReplaySeconds = seconds;
        _changed();
    }

    public string ReplayError
    {
        get => _replayError;
        private set { if (Set(ref _replayError, value)) Raise(nameof(HasReplayError)); }
    }

    public bool HasReplayError => _replayError.Length > 0;

    public string HotkeyError
    {
        get => _hotkeyError;
        private set { if (Set(ref _hotkeyError, value)) Raise(nameof(HasHotkeyError)); }
    }

    public bool HasHotkeyError => _hotkeyError.Length > 0;

    internal void ApplyTo(StreamConfig config)
    {
        config.ReplayBufferSeconds = ReplaySeconds;
        config.HotkeyGoLive = ActiveHotkeys.GoLive;
        config.HotkeyStop = ActiveHotkeys.Stop;
        config.HotkeyMute = ActiveHotkeys.Mute;
        config.HotkeyLayoutSwitch = ActiveHotkeys.LayoutSwitch;
        config.HotkeySaveReplay = ActiveHotkeys.SaveReplay;
        config.HotkeyTake = ActiveHotkeys.Take;
    }

    private void ApplyHotkeys()
    {
        var typed = Typed();
        if (!StudioHotkeys.TryValidateSet(typed, out var error))
        {
            HotkeyError = Explain(error);
            return;
        }

        HotkeyError = string.Empty;
        ActiveHotkeys = typed;
        _changed();
    }

    private StudioHotkeys Typed()
    {
        var d = StudioHotkeys.CreateDefaults();
        string At(int i, string fallback) => string.IsNullOrWhiteSpace(Hotkeys[i].Text) ? fallback : Hotkeys[i].Text.Trim();
        return new StudioHotkeys
        {
            GoLive = At(0, d.GoLive),
            Stop = At(1, d.Stop),
            Mute = At(2, d.Mute),
            LayoutSwitch = At(3, d.LayoutSwitch),
            SaveReplay = At(4, d.SaveReplay),
            Take = At(5, d.Take)
        };
    }

    private static string Explain(string? error)
    {
        var plain = error switch
        {
            null => "That shortcut cannot be used.",
            _ when error.Contains("different", StringComparison.Ordinal) => "Each action needs a different shortcut.",
            _ when error.Contains("reserved", StringComparison.Ordinal) => "Windows or PulseCast already uses that shortcut.",
            _ => "Type a shortcut like F9 or Ctrl+M."
        };
        return plain + " Your earlier shortcuts still work.";
    }
}
