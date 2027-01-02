using PulseCast.App.Capture;
using PulseCast.App.Models;
using PulseCast.Studio.Mvvm;

namespace PulseCast.Studio.ViewModels;

/// <summary>Microphone choice, saved choices, and notices for the Sound panel.</summary>
public sealed partial class MixerViewModel
{
    public const string IdleLevelsNote = "Levels appear once you start.";

    private AudioMixer _mixer = null!;
    private string _notice = string.Empty;
    private bool _live;
    private RelayCommand? _dismiss;

    /// <summary>Supplies the microphone list and choice.</summary>
    public ShellViewModel? Shell { get; private set; }

    public bool ShowIdleNote => !_live;
    public string Notice => _notice;
    public bool HasNotice => _notice.Length > 0;
    public RelayCommand DismissNotice => _dismiss ??= new RelayCommand(() => ShowNotice(null));

    internal void Attach(ShellViewModel shell, AudioMixer mixer, SoundPreferences? saved)
    {
        Shell = shell;
        _mixer = mixer;
        if (saved is null) return;
        Restore(mixer.Microphone, saved.MicrophoneVolume, saved.MicrophoneMuted);
        Restore(mixer.Desktop, saved.ComputerVolume, saved.ComputerMuted);
        Restore(mixer.Phone, saved.PhoneVolume, saved.PhoneMuted);
        if (saved.MicrophoneMutedByHotkey || saved.PhoneMutedByHotkey)
            mixer.HotkeyMuted = (saved.MicrophoneMutedByHotkey, saved.PhoneMutedByHotkey);
        _phone.Refresh();
        Refresh();
    }

    private static void Restore(AudioMixerChannel channel, double volume, bool muted)
    {
        channel.Level = (float)(volume / 100);
        channel.IsMuted = muted;
    }

    internal SoundPreferences? Capture(string? microphoneId) => SoundPreferences.Normalize(new SoundPreferences
    {
        MicrophoneId = microphoneId,
        MicrophoneVolume = Percent(_mixer.Microphone),
        MicrophoneMuted = _mixer.Microphone.IsMuted,
        ComputerVolume = Percent(_mixer.Desktop),
        ComputerMuted = _mixer.Desktop.IsMuted,
        PhoneVolume = Percent(_mixer.Phone),
        PhoneMuted = _mixer.Phone.IsMuted,
        MicrophoneMutedByHotkey = _mixer.HotkeyMuted?.Mic == true,
        PhoneMutedByHotkey = _mixer.HotkeyMuted?.Phone == true
    });

    private static double Percent(AudioMixerChannel channel) => Math.Round(channel.Level * 100.0, 2);

    internal void SetLive(bool live) => Set(ref _live, live, nameof(ShowIdleNote));

    internal void ShowNotice(string? notice)
    {
        if (Set(ref _notice, notice ?? string.Empty, nameof(Notice))) Raise(nameof(HasNotice));
    }
}
