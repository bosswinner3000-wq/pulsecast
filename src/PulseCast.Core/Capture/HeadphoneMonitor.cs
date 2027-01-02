using PulseCast.App.Capture.Wasapi;

namespace PulseCast.App.Capture;

/// <summary>Plays 48 kHz s16 stereo PCM on one output device. Used from one thread only.</summary>
internal interface IMonitorOutput : IDisposable
{
    /// <summary>Queues audio without blocking. Returns false when the device is gone.</summary>
    bool Write(ReadOnlySpan<byte> pcm);
}

internal interface IMonitorOutputBackend
{
    IReadOnlyList<AudioEndpointInfo> ListOutputs();

    IMonitorOutput? Open(string deviceId);
}

/// <summary>Desktop capture that can leave out audio played by this app.</summary>
internal interface ISelfExcludingLoopback
{
    /// <summary>True while capture is known to leave out this app's audio.</summary>
    bool IsExcludingSelf { get; }

    /// <summary>Asks capture to switch. Returns whether it now excludes this app.</summary>
    bool SetExcludeSelf(bool exclude, CancellationToken token);
}

/// <summary>
/// Headphone monitoring settings and status shared by the mixer and any UI.
/// Which sources are heard comes from <see cref="AudioMixerChannel.MonitoringEnabled"/>.
/// </summary>
public sealed class HeadphoneMonitor
{
    public const string ToggleLabel = "Monitor";
    public const string DeviceLabel = "Listen on";
    public const string AutomaticDeviceName = "Windows default";

    internal const string IdleStatus = "Turn on Monitor to hear a source in your headphones.";
    internal const string WaitingStatus = "You'll hear monitored audio once capture starts.";
    internal const string NeedsSecondDeviceStatus =
        "Monitoring is silent: desktop audio records this device. Choose another device under Listen on.";
    internal const string SharedUnavailableStatus =
        "Monitoring is silent: this PC can't keep monitored audio out of desktop audio. Connect a second output device and choose it under Listen on.";
    internal const string NoDeviceStatus = "Monitoring is silent: that playback device isn't available.";
    internal const string FailedStatus = "Monitoring stopped: the playback device couldn't play. Turn Monitor off for both sources, then on again to retry.";

    private readonly AudioMixer _mixer;
    private string? _deviceId;
    private string? _sessionStatus;

    internal HeadphoneMonitor(AudioMixer mixer, IMonitorOutputBackend backend)
    {
        _mixer = mixer;
        Backend = backend;
    }

    internal IMonitorOutputBackend Backend { get; set; }

    /// <summary>Chosen output device id, or null for the Windows default.</summary>
    public string? DeviceId
    {
        get => Volatile.Read(ref _deviceId);
        set => Volatile.Write(ref _deviceId, string.IsNullOrWhiteSpace(value) ? null : value);
    }

    public bool IsRequested => _mixer.Microphone.MonitoringEnabled || _mixer.Desktop.MonitoringEnabled
        || _mixer.Phone.MonitoringEnabled;

    /// <summary>Plain status line for the UI.</summary>
    public string Status => !IsRequested ? IdleStatus : Volatile.Read(ref _sessionStatus) ?? WaitingStatus;

    public static string DescribeToggle(string sourceName)
        => $"Play {sourceName} in your headphones. Use a different device from the one desktop audio records.";

    /// <summary>Output devices the user can listen on. Empty when none can be listed.</summary>
    public IReadOnlyList<AudioEndpointInfo> ListDevices()
    {
        try
        {
            return Backend.ListOutputs();
        }
        catch (Exception)
        {
            return [];
        }
    }

    internal string? SessionStatus => Volatile.Read(ref _sessionStatus);

    /// <summary>
    /// Picker entries: the Windows default first, then each device. A chosen device that
    /// is missing stays listed, so refreshing never moves playback to another device.
    /// </summary>
    public IReadOnlyList<MonitorDeviceChoice> ListChoices()
    {
        var choices = new List<MonitorDeviceChoice> { new(null, AutomaticDeviceName) };
        var devices = ListDevices();
        choices.AddRange(devices.Select(d => new MonitorDeviceChoice(d.Id, d.Name)));
        if (DeviceId is { } chosen && ChooseDevice(devices, chosen) is null)
        {
            choices.Add(new MonitorDeviceChoice(chosen, "Unavailable device"));
        }

        return choices;
    }

    internal void SetSessionStatus(string? status) => Volatile.Write(ref _sessionStatus, status);

    internal static IMonitorOutputBackend CreateDefaultBackend() => new WasapiMonitorBackend();

    /// <summary>Picks the output device, or null when the chosen one is missing.</summary>
    internal static AudioEndpointInfo? ChooseDevice(IReadOnlyList<AudioEndpointInfo> outputs, string? requestedId)
    {
        if (requestedId is not null)
        {
            return outputs.FirstOrDefault(o => SameDevice(o.Id, requestedId));
        }

        return outputs.FirstOrDefault(o => o.IsDefault) ?? outputs.FirstOrDefault();
    }

    /// <summary>
    /// Whether playing on <paramref name="outputId"/> would be recorded by desktop capture.
    /// An unresolved capture device is treated as overlapping.
    /// </summary>
    internal static bool WouldFeedBack(string outputId, AudioEndpointInfo? captured)
        => captured is not null
           && (string.IsNullOrWhiteSpace(captured.Id)
               || captured.Id.StartsWith("@default/", StringComparison.OrdinalIgnoreCase)
               || SameDevice(outputId, captured.Id));

    /// <summary>
    /// Exclusion captures apps on every output, so it is allowed only when
    /// <paramref name="outputId"/> is the single active output device.
    /// </summary>
    internal static bool IsOnlyOutput(IReadOnlyList<AudioEndpointInfo> outputs, string outputId)
        => outputs.Count == 1 && SameDevice(outputs[0].Id, outputId);

    private static bool SameDevice(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}

/// <summary>One entry in the Listen on picker. A null id means the Windows default.</summary>
public sealed record MonitorDeviceChoice(string? Id, string Name)
{
    public override string ToString() => Name;
}
