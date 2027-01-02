using System.Text.Json.Serialization;
using PulseCast.App.Services;

namespace PulseCast.App.Models;

/// <summary>Saved microphone choice, volumes (percent), and mutes. Holds no secret.</summary>
public sealed record SoundPreferences
{
    private const int MaxDeviceIdLength = 512;

    /// <summary>Windows device id, or null for the default microphone.</summary>
    public string? MicrophoneId { get; init; }
    public double MicrophoneVolume { get; init; } = 100;
    public bool MicrophoneMuted { get; init; }
    public double ComputerVolume { get; init; } = 100;
    public bool ComputerMuted { get; init; }
    public double PhoneVolume { get; init; } = 100;
    public bool PhoneMuted { get; init; }

    /// <summary>The mute hotkey muted this microphone, so the next press unmutes only what it muted.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool MicrophoneMutedByHotkey { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool PhoneMutedByHotkey { get; init; }

    /// <summary>Limits applied. Null when everything is at its default, so nothing needs storing.</summary>
    internal static SoundPreferences? Normalize(SoundPreferences? sound)
    {
        if (sound is null) return null;
        var id = sound.MicrophoneId?.Trim();
        var byHotkey = sound.MicrophoneMuted && sound.PhoneMuted;
        var clean = sound with
        {
            MicrophoneId = string.IsNullOrEmpty(id) || id.Length > MaxDeviceIdLength
                || string.Equals(id, AudioEndpointChoices.DefaultMicrophone.Id, StringComparison.OrdinalIgnoreCase) ? null : id,
            MicrophoneVolume = Volume(sound.MicrophoneVolume),
            ComputerVolume = Volume(sound.ComputerVolume),
            PhoneVolume = Volume(sound.PhoneVolume),
            MicrophoneMutedByHotkey = byHotkey && sound.MicrophoneMutedByHotkey,
            PhoneMutedByHotkey = byHotkey && sound.PhoneMutedByHotkey
        };
        return clean == new SoundPreferences() ? null : clean;
    }

    private static double Volume(double value) => double.IsFinite(value) ? Math.Round(Math.Clamp(value, 0, 100), 2) : 100;
}
