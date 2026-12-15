using System.Windows.Forms;
using PulseCast.App.Capture;

namespace PulseCast.App.Services;

/// <summary>
/// Milestone 5.3 hotkeys for go live, stop, mute, and layout switch — configured in Advanced.
/// </summary>
public sealed class StudioHotkeys
{
    public const bool ConfiguredInAdvanced = true;

    public string GoLive { get; set; } = "F9";
    public string Stop { get; set; } = "F10";
    public string Mute { get; set; } = "F8";
    public string LayoutSwitch { get; set; } = "F7";

    public static StudioHotkeys CreateDefaults() => new();

    public static NamedLayoutKind NextLayout(NamedLayoutKind current) => current switch
    {
        NamedLayoutKind.Screen => NamedLayoutKind.ScreenAndCamera,
        NamedLayoutKind.ScreenAndCamera => NamedLayoutKind.Camera,
        _ => NamedLayoutKind.Screen
    };

    public static bool TryParse(string? text, out HotkeyChord chord)
    {
        chord = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var parts = text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            return false;
        }

        var modifiers = Keys.None;
        Keys key = Keys.None;
        for (var i = 0; i < parts.Length; i++)
        {
            var part = parts[i];
            if (string.Equals(part, "Ctrl", StringComparison.OrdinalIgnoreCase)
                || string.Equals(part, "Control", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= Keys.Control;
                continue;
            }

            if (string.Equals(part, "Shift", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= Keys.Shift;
                continue;
            }

            if (string.Equals(part, "Alt", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= Keys.Alt;
                continue;
            }

            if (i != parts.Length - 1)
            {
                return false;
            }

            if (!Enum.TryParse(part, ignoreCase: true, out key) || key == Keys.None)
            {
                return false;
            }
        }

        if (key == Keys.None)
        {
            return false;
        }

        chord = new HotkeyChord(key, modifiers);
        return true;
    }
}

public readonly record struct HotkeyChord(Keys Key, Keys Modifiers);

/// <summary>Thin command surface for hotkeys. Milestone 5.4 extends this via <c>ILocalControlSurface</c>.</summary>
public interface ISessionCommands
{
    void GoLive();
    void Stop();
    void ToggleMute();
    void SwitchLayout();
}

/// <summary>Dispatches Advanced hotkey chords to session commands.</summary>
public sealed class HotkeyDispatcher
{
    private readonly StudioHotkeys _hotkeys;
    private readonly ISessionCommands _commands;

    public HotkeyDispatcher(StudioHotkeys hotkeys, ISessionCommands commands)
    {
        _hotkeys = hotkeys ?? throw new ArgumentNullException(nameof(hotkeys));
        _commands = commands ?? throw new ArgumentNullException(nameof(commands));
    }

    public bool TryHandle(Keys key, Keys modifiers)
    {
        var normalizedMods = modifiers & (Keys.Control | Keys.Shift | Keys.Alt);
        if (Matches(_hotkeys.GoLive, key, normalizedMods))
        {
            _commands.GoLive();
            return true;
        }

        if (Matches(_hotkeys.Stop, key, normalizedMods))
        {
            _commands.Stop();
            return true;
        }

        if (Matches(_hotkeys.Mute, key, normalizedMods))
        {
            _commands.ToggleMute();
            return true;
        }

        if (Matches(_hotkeys.LayoutSwitch, key, normalizedMods))
        {
            _commands.SwitchLayout();
            return true;
        }

        return false;
    }

    private static bool Matches(string binding, Keys key, Keys modifiers)
    {
        if (!StudioHotkeys.TryParse(binding, out var chord))
        {
            return false;
        }

        return chord.Key == key && chord.Modifiers == modifiers;
    }
}
