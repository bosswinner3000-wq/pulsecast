using System.Windows.Forms;
using PulseCast.App.Capture;

namespace PulseCast.App.Services;

/// <summary>
/// Milestone 5.3 hotkeys for go live, stop, mute, and layout switch — configured in Advanced.
/// These are window-focus hotkeys, not claimed OS-global RegisterHotKey bindings.
/// </summary>
public sealed class StudioHotkeys
{
    public const bool ConfiguredInAdvanced = true;

    public const string FocusHonesty =
        "Hotkeys work while the PulseCast window is focused; OS-wide global hotkey contention is not claimed proven green here.";

    public string GoLive { get; set; } = "F9";
    public string Stop { get; set; } = "F10";
    public string Mute { get; set; } = "F8";
    public string LayoutSwitch { get; set; } = "F7";
    public string SaveReplay { get; set; } = "F11";
    public string Take { get; set; } = "F6";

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

            if (!TryParseKey(part, out key))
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

    internal static bool TryParseKey(string part, out Keys key)
    {
        key = Keys.None;
        if (part.Length == 1 && part[0] is >= '0' and <= '9')
        {
            key = Keys.D0 + (part[0] - '0');
            return true;
        }

        return Enum.TryParse(part, ignoreCase: true, out key) && key != Keys.None;
    }

    public static bool TryValidate(string? text, out string? error)
    {
        if (!TryParse(text, out var chord))
        {
            error = "Hotkey must look like F9 or Ctrl+M.";
            return false;
        }

        if (IsReserved(chord))
        {
            error = "That key combination is reserved and cannot be used as a PulseCast hotkey.";
            return false;
        }

        error = null;
        return true;
    }

    public static bool TryValidateSet(StudioHotkeys hotkeys, out string? error)
    {
        ArgumentNullException.ThrowIfNull(hotkeys);
        if (!TryValidate(hotkeys.GoLive, out error)
            || !TryValidate(hotkeys.Stop, out error)
            || !TryValidate(hotkeys.Mute, out error)
            || !TryValidate(hotkeys.LayoutSwitch, out error)
            || !TryValidate(hotkeys.SaveReplay, out error)
            || !TryValidate(hotkeys.Take, out error))
        {
            return false;
        }

        var chords = new HashSet<HotkeyChord>();
        foreach (var binding in new[]
                 {
                     hotkeys.GoLive, hotkeys.Stop, hotkeys.Mute, hotkeys.LayoutSwitch, hotkeys.SaveReplay, hotkeys.Take
                 })
        {
            TryParse(binding, out var chord);
            if (!chords.Add(chord))
            {
                error = "Each action needs a different hotkey.";
                return false;
            }
        }

        error = null;
        return true;
    }

    public static bool IsReserved(HotkeyChord chord)
    {
        if (chord.Key is Keys.ShiftKey or Keys.ControlKey or Keys.Menu or Keys.LWin or Keys.RWin
            or Keys.Escape or Keys.Tab or Keys.Enter or Keys.Return)
        {
            return true;
        }

        if (chord.Modifiers == Keys.Alt && chord.Key == Keys.F4)
        {
            return true;
        }

        if (chord.Modifiers == Keys.Control
            && chord.Key is Keys.C or Keys.V or Keys.X or Keys.A or Keys.Z or Keys.Y)
        {
            return true;
        }

        return false;
    }

    public static bool IsTypingTarget(Control? control)
    {
        while (control is not null)
        {
            if (control is TextBoxBase or NumericUpDown)
            {
                return true;
            }

            if (control is ComboBox combo && combo.DropDownStyle != ComboBoxStyle.DropDownList)
            {
                return true;
            }

            control = control.Parent;
        }

        return false;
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
    void SaveReplay();
    void Take();
}

/// <summary>Dispatches Advanced hotkey chords to session commands.</summary>
public sealed class HotkeyDispatcher
{
    private readonly StudioHotkeys _hotkeys;
    private readonly ISessionCommands _commands;
    private bool _disposed;

    public HotkeyDispatcher(StudioHotkeys hotkeys, ISessionCommands commands)
    {
        _hotkeys = hotkeys ?? throw new ArgumentNullException(nameof(hotkeys));
        _commands = commands ?? throw new ArgumentNullException(nameof(commands));
    }

    public bool IsDisposed => _disposed;

    public void Dispose() => _disposed = true;

    public bool TryHandle(Keys key, Keys modifiers)
    {
        if (_disposed)
        {
            return false;
        }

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

        if (Matches(_hotkeys.SaveReplay, key, normalizedMods))
        {
            _commands.SaveReplay();
            return true;
        }

        if (Matches(_hotkeys.Take, key, normalizedMods))
        {
            _commands.Take();
            return true;
        }

        return false;
    }

    private static bool Matches(string binding, Keys key, Keys modifiers)
    {
        if (!StudioHotkeys.TryValidate(binding, out _))
        {
            return false;
        }

        if (!StudioHotkeys.TryParse(binding, out var chord))
        {
            return false;
        }

        return chord.Key == key && chord.Modifiers == modifiers;
    }
}
