namespace PulseCast.App.Capture;

/// <summary>
/// Milestone 4.1 slim mixer on the 1.3 WASAPI mic + desktop path.
/// Defaults stay Default microphone / Default desktop audio at the device picker;
/// this strip adds level, mute, optional monitoring, and filters off until asked.
/// </summary>
public sealed class AudioMixer
{
    public AudioMixer()
    {
        Microphone = new AudioMixerChannel(AudioMixerChannelId.Microphone, "Microphone");
        Desktop = new AudioMixerChannel(AudioMixerChannelId.Desktop, "Desktop audio");
    }

    public AudioMixerChannel Microphone { get; }
    public AudioMixerChannel Desktop { get; }

    /// <summary>
    /// Per-source routing beyond mic + desktop waits on richer 3.x source graphs.
    /// </summary>
    public string MultiSourceRoutingHonesty { get; } =
        "Mic and desktop only for now — multi-source audio routing comes later.";

    /// <summary>
    /// Monitor checkboxes store a per-source mark only. Headphone/speaker playback is not wired.
    /// </summary>
    public string MonitoringHonesty { get; } =
        "Monitor is a per-source mark only — headphone and speaker playback is not wired yet, so checking Monitor does not play audio locally.";

    /// <summary>
    /// Meters show processed mix peaks from the capture session, not a simulated hardware loopback.
    /// </summary>
    public string MeterHonesty { get; } =
        "Level meters stay at zero until a capture session is processing mic or desktop audio, and drop back to zero when chunks stop arriving.";

    public AudioMixerChannel Get(AudioMixerChannelId id) => id switch
    {
        AudioMixerChannelId.Microphone => Microphone,
        AudioMixerChannelId.Desktop => Desktop,
        _ => throw new ArgumentOutOfRangeException(nameof(id))
    };

    /// <summary>Process one channel's s16 stereo buffer (mute / level / filters) and update its meter.</summary>
    public void ProcessChannel(AudioMixerChannelId id, Span<byte> pcmS16Stereo)
        => Get(id).ProcessS16Stereo(pcmS16Stereo);

    /// <summary>Zero meters (and filter envelopes) on privacy-off / stop flush.</summary>
    public void ResetMeters()
    {
        Microphone.ResetMeter();
        Desktop.ResetMeter();
    }
}
