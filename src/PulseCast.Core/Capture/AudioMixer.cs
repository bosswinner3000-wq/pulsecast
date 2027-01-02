namespace PulseCast.App.Capture;

/// <summary>
/// Milestone 4.1 slim mixer on the 1.3 WASAPI mic + desktop path.
/// Milestone 4.2 adds filter-latency compensation and measured sync status.
/// Defaults stay Default microphone / Default desktop audio at the device picker;
/// this strip adds level, mute, optional monitoring, and filters off until asked.
/// </summary>
public sealed partial class AudioMixer
{
    private readonly AudioDelayBuffer _microphoneDelay = new();
    private readonly AudioDelayBuffer _desktopDelay = new();
    private readonly AudioDelayBuffer _phoneDelay = new();

    public AudioMixer()
    {
        Microphone = new AudioMixerChannel(AudioMixerChannelId.Microphone, "Microphone");
        Desktop = new AudioMixerChannel(AudioMixerChannelId.Desktop, "Desktop audio");
        Phone = new AudioMixerChannel(AudioMixerChannelId.Phone, "Phone microphone");
        Monitor = new HeadphoneMonitor(this, HeadphoneMonitor.CreateDefaultBackend());
    }

    public AudioMixerChannel Microphone { get; }
    public AudioMixerChannel Desktop { get; }
    /// <summary>Microphone of the browser phone camera.</summary>
    public AudioMixerChannel Phone { get; }
    /// <summary>Local headphone playback of the sources marked for monitoring.</summary>
    public HeadphoneMonitor Monitor { get; }

    /// <summary>
    /// Per-source routing beyond mic + desktop waits on richer 3.x source graphs.
    /// </summary>
    public string MultiSourceRoutingHonesty { get; } =
        "Mic, desktop, and phone microphone only for now — multi-source audio routing comes later.";

    public string MonitoringHonesty { get; } =
        "Monitor plays a source in your headphones while capture runs. Listen on a different device from the one desktop audio records. If this PC has only one output device, turning Monitor on or off can briefly interrupt desktop audio for viewers. Use headphones so your microphone doesn't pick it up.";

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
        AudioMixerChannelId.Phone => Phone,
        _ => throw new ArgumentOutOfRangeException(nameof(id))
    };

    /// <summary>
    /// Pair-path output delay (ms): delay only the earlier channel by the declared
    /// filter-budget difference, plus that channel's manual Advanced offset.
    /// Built-in filter latencies are declared budgets, not measured look-ahead.
    /// </summary>
    public double ComputeOutputDelayMs(AudioMixerChannelId id)
    {
        var channel = Get(id);
        if (id == AudioMixerChannelId.Phone)
        {
            return ComputeSoloDelayMs(id);
        }

        var peer = id == AudioMixerChannelId.Microphone ? Desktop : Microphone;
        var compensation = Math.Max(0, peer.ReportedFilterDelayMs - channel.ReportedFilterDelayMs);
        return ClampDelayMs(compensation + channel.ManualSyncOffsetMs);
    }

    /// <summary>
    /// Solo-path output delay (ms): only this channel's manual offset.
    /// A missing peer's filter budget is not applied.
    /// </summary>
    public double ComputeSoloDelayMs(AudioMixerChannelId id)
        => ClampDelayMs(Get(id).ManualSyncOffsetMs);

    /// <summary>Process one channel's s16 stereo buffer (mute / level / filters) and update its meter.</summary>
    public void ProcessChannel(AudioMixerChannelId id, Span<byte> pcmS16Stereo)
        => Get(id).ProcessS16Stereo(pcmS16Stereo);

    /// <summary>
    /// Process both channels, then delay only the earlier source by the declared
    /// filter-budget difference so a filtered mic is not late relative to desktop.
    /// </summary>
    public void ProcessAlignedPair(Span<byte> microphonePcm, Span<byte> desktopPcm)
    {
        ProcessChannel(AudioMixerChannelId.Microphone, microphonePcm);
        ProcessChannel(AudioMixerChannelId.Desktop, desktopPcm);
        ApplySyncDelays(microphonePcm, desktopPcm);
    }

    /// <summary>Process a single active channel and apply only its manual offset delay.</summary>
    public void ProcessAlignedSolo(AudioMixerChannelId id, Span<byte> pcmS16Stereo)
    {
        ProcessChannel(id, pcmS16Stereo);
        var delay = GetDelayBuffer(id);
        delay.SetDelayMs(ComputeSoloDelayMs(id));
        delay.Process(pcmS16Stereo);
    }

    /// <summary>Zero meters (and filter envelopes) on privacy-off / stop flush; reset delay lines.</summary>
    public void ResetMeters()
    {
        Microphone.ResetMeter();
        Desktop.ResetMeter();
        Phone.ResetMeter();
        _phoneDelay.Reset();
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
        AudioMixerChannelId.Phone => _phoneDelay,
        _ => throw new ArgumentOutOfRangeException(nameof(id))
    };

    private static double ClampDelayMs(double delayMs)
    {
        if (!double.IsFinite(delayMs))
        {
            return 0;
        }

        return Math.Clamp(delayMs, 0, AudioDelayBuffer.MaxDelayMs);
    }
}
