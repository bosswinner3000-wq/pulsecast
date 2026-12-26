namespace PulseCast.App.Capture;

/// <summary>
/// Milestone 4.1 slim mixer on the 1.3 WASAPI mic + desktop path.
/// Milestone 4.2 adds filter-latency compensation and measured sync status.
/// Defaults stay Default microphone / Default desktop audio at the device picker;
/// this strip adds level, mute, optional monitoring, and filters off until asked.
/// </summary>
public sealed class AudioMixer
{
    private readonly AudioDelayBuffer _microphoneDelay = new();
    private readonly AudioDelayBuffer _desktopDelay = new();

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

    /// <summary>
    /// Honest limit: built-in filters + sync compensation only — no deep VST rack.
    /// OBS stays ahead on third-party plugin chains.
    /// </summary>
    public string DeepVstHonesty { get; } =
        "No deep VST rack — built-in Reduce noise / EQ / Compressor with delay compensation only. OBS stays ahead on plugin chains.";

    /// <summary>
    /// Sync status is measured-only. Live A/V drift is not probed into this strip.
    /// Manual offset is a delay line, not a hardware clock sync.
    /// </summary>
    public string SyncHonesty { get; } =
        "Sync status stays at Not measured yet until a measured skew value is supplied; this strip does not invent live drift from filter delay or hardware clocks. Manual offset can only delay a source; a negative offset pulls earlier only against existing compensation delay. Filter compensation uses declared built-in budgets, not a measured VST look-ahead.";

    public AudioMixerChannel Get(AudioMixerChannelId id) => id switch
    {
        AudioMixerChannelId.Microphone => Microphone,
        AudioMixerChannelId.Desktop => Desktop,
        _ => throw new ArgumentOutOfRangeException(nameof(id))
    };

    /// <summary>
    /// Output delay (ms) for a channel: filter-max compensation so a filtered mic is not late,
    /// plus that channel's manual Advanced offset.
    /// </summary>
    public double ComputeOutputDelayMs(AudioMixerChannelId id)
    {
        var channel = Get(id);
        var peer = id == AudioMixerChannelId.Microphone ? Desktop : Microphone;
        var filterMax = Math.Max(channel.ReportedFilterDelayMs, peer.ReportedFilterDelayMs);
        var delay = filterMax + channel.ManualSyncOffsetMs;
        if (!double.IsFinite(delay))
        {
            return 0;
        }

        return Math.Clamp(delay, 0, AudioDelayBuffer.MaxDelayMs);
    }

    /// <summary>Process one channel's s16 stereo buffer (mute / level / filters) and update its meter.</summary>
    public void ProcessChannel(AudioMixerChannelId id, Span<byte> pcmS16Stereo)
        => Get(id).ProcessS16Stereo(pcmS16Stereo);

    /// <summary>
    /// Process both channels, then apply sync compensation delay lines so filter delay
    /// does not leave the filtered mic late relative to desktop.
    /// </summary>
    public void ProcessAlignedPair(Span<byte> microphonePcm, Span<byte> desktopPcm)
    {
        ProcessChannel(AudioMixerChannelId.Microphone, microphonePcm);
        ProcessChannel(AudioMixerChannelId.Desktop, desktopPcm);
        ApplySyncDelays(microphonePcm, desktopPcm);
    }

    /// <summary>Process a single active channel and apply its sync delay.</summary>
    public void ProcessAlignedSolo(AudioMixerChannelId id, Span<byte> pcmS16Stereo)
    {
        ProcessChannel(id, pcmS16Stereo);
        var delay = GetDelayBuffer(id);
        delay.SetDelayMs(ComputeOutputDelayMs(id));
        delay.Process(pcmS16Stereo);
    }

    /// <summary>Zero meters (and filter envelopes) on privacy-off / stop flush; reset delay lines.</summary>
    public void ResetMeters()
    {
        Microphone.ResetMeter();
        Desktop.ResetMeter();
        _microphoneDelay.Reset();
        _desktopDelay.Reset();
    }

    private void ApplySyncDelays(Span<byte> microphonePcm, Span<byte> desktopPcm)
    {
        _microphoneDelay.SetDelayMs(ComputeOutputDelayMs(AudioMixerChannelId.Microphone));
        _desktopDelay.SetDelayMs(ComputeOutputDelayMs(AudioMixerChannelId.Desktop));
        _microphoneDelay.Process(microphonePcm);
        _desktopDelay.Process(desktopPcm);
    }

    private AudioDelayBuffer GetDelayBuffer(AudioMixerChannelId id) => id switch
    {
        AudioMixerChannelId.Microphone => _microphoneDelay,
        AudioMixerChannelId.Desktop => _desktopDelay,
        _ => throw new ArgumentOutOfRangeException(nameof(id))
    };
}
