namespace PulseCast.App.Capture;

public sealed partial class AudioMixer
{
    private (bool Mic, bool Phone, int MicChanges, int PhoneChanges)? _hotkeyMuted;

    /// <summary>
    /// Microphones the mute hotkey muted. Kept with the mixer so it can be saved and restored.
    /// Any later mute change voids it.
    /// </summary>
    internal (bool Mic, bool Phone)? HotkeyMuted
    {
        get => _hotkeyMuted is { } m && m.MicChanges == Microphone.MuteChanges && m.PhoneChanges == Phone.MuteChanges
            ? (m.Mic, m.Phone)
            : null;
        set => _hotkeyMuted = value is { } m ? (m.Mic, m.Phone, Microphone.MuteChanges, Phone.MuteChanges) : null;
    }
}
