using System.Collections.ObjectModel;
using System.Globalization;
using PulseCast.App.Capture;
using PulseCast.Studio.Mvvm;

namespace PulseCast.Studio.ViewModels;

/// <summary>Sound controls over the engine mixer.</summary>
public sealed partial class MixerViewModel : ObservableObject
{
    private readonly HeadphoneMonitor _monitor;
    private bool _filtersOpen;
    private bool _monitoring;
    private bool _loadingDevices;
    private string _monitorStatus;

    private readonly MixerChannelViewModel _phone;
    private readonly Func<bool> _phoneInUse;

    internal MixerViewModel(AudioMixer mixer, Func<bool>? phoneInUse = null)
    {
        _phoneInUse = phoneInUse ?? (() => false);
        _phone = new MixerChannelViewModel(mixer.Phone, mixer.Phone.PlainName, RefreshMonitor);
        _monitor = mixer.Monitor;
        _monitorStatus = _monitor.Status;
        Channels =
        [
            new MixerChannelViewModel(mixer.Microphone, "Microphone", RefreshMonitor),
            new MixerChannelViewModel(mixer.Desktop, "Computer sound", RefreshMonitor)
        ];
        ToggleFilters = new RelayCommand(() =>
        {
            _filtersOpen = !_filtersOpen;
            Raise(nameof(AreFiltersOpen));
            Raise(nameof(FiltersLabel));
        });
    }

    public ObservableCollection<MixerChannelViewModel> Channels { get; }

    /// <summary>With a third channel, names move above the sliders so they fit a small window.</summary>
    public bool IsCrowded => Channels.Contains(_phone);
    public RelayCommand ToggleFilters { get; }
    public bool AreFiltersOpen => _filtersOpen;
    public string FiltersLabel => _filtersOpen ? "Hide options" : "More options";

    // Headphone monitoring

    public bool IsMonitoring => _monitoring;
    public string MonitorStatus => _monitorStatus;
    public IReadOnlyList<MonitorDeviceChoice> MonitorDevices { get; private set; } =
        [new(null, HeadphoneMonitor.AutomaticDeviceName)];

    public MonitorDeviceChoice? MonitorDevice
    {
        get => MonitorDevices.FirstOrDefault(d => string.Equals(d.Id, _monitor.DeviceId, StringComparison.OrdinalIgnoreCase))
            ?? MonitorDevices[0];
        set
        {
            if (_loadingDevices || value is null || value.Id == _monitor.DeviceId) return;
            _monitor.DeviceId = value.Id;
            Raise();
        }
    }

    /// <summary>Lists playback devices again. Called when monitoring starts and when the picker opens.</summary>
    internal void LoadMonitorDevices()
    {
        var choices = _monitor.ListChoices();
        if (choices.SequenceEqual(MonitorDevices)) return;
        _loadingDevices = true;
        try
        {
            MonitorDevices = choices;
            Raise(nameof(MonitorDevices));
            Raise(nameof(MonitorDevice));
        }
        finally
        {
            _loadingDevices = false;
        }
    }

    private void RefreshMonitor()
    {
        var on = _monitor.IsRequested;
        if (on && !_monitoring) LoadMonitorDevices();
        Set(ref _monitoring, on, nameof(IsMonitoring));
        Set(ref _monitorStatus, _monitor.Status, nameof(MonitorStatus));
    }

    /// <summary>Reads meters and picks up changes made elsewhere, such as a mute shortcut.</summary>
    internal void Refresh()
    {
        var showPhone = _phoneInUse();
        if (showPhone != IsCrowded)
        {
            if (showPhone)
            {
                Channels.Add(_phone);
            }
            else
            {
                Channels.Remove(_phone);
                // A hidden channel must not keep monitoring on.
                _phone.IsMonitored = false;
            }

            Raise(nameof(IsCrowded));
        }

        foreach (var channel in Channels) channel.Refresh();
        RefreshMonitor();
    }
}

public sealed class MixerChannelViewModel : ObservableObject
{
    private readonly AudioMixerChannel _channel;
    private double _meter;
    private bool _muted;
    private double _volume;
    private string _sync;
    private string _delayText;

    private readonly Action _monitorChanged;
    private bool _monitored;

    internal MixerChannelViewModel(AudioMixerChannel channel, string name, Action monitorChanged)
    {
        _channel = channel;
        _monitorChanged = monitorChanged;
        _monitored = channel.MonitoringEnabled;
        Name = name;
        _muted = channel.IsMuted;
        _volume = ReadVolume();
        _sync = ReadSync();
        _delayText = ((int)Math.Round(channel.ManualSyncOffsetMs)).ToString(CultureInfo.InvariantCulture);
    }

    public string Name { get; }
    public bool IsMicrophone => _channel.Id == AudioMixerChannelId.Microphone;
    public string VolumeName => $"{Name} volume";
    public string MuteName => $"Mute {Name.ToLowerInvariant()}";
    public string MeterName => $"{Name} level";
    public string NoiseName => $"Reduce noise on {Name.ToLowerInvariant()}";
    public string EqName => $"Clearer voice on {Name.ToLowerInvariant()}";
    public string CompressorName => $"Even out volume on {Name.ToLowerInvariant()}";
    public string DelayLabel => $"{Name} delay (ms)";

    public double Volume
    {
        get => _volume;
        set
        {
            if (Math.Abs(value - _volume) < 0.01) return;
            _channel.Level = (float)(Math.Clamp(value, 0, 100) / 100);
            Set(ref _volume, ReadVolume());
        }
    }

    public bool IsMuted
    {
        get => _muted;
        set
        {
            _channel.IsMuted = value;
            if (Set(ref _muted, value)) Raise(nameof(MuteLabel));
        }
    }

    public string MuteLabel => _muted ? "Muted" : "Mute";
    public double Meter => _meter;
    public string SyncStatus => "Sync: " + _sync;

    /// <summary>
    /// Hidden until a real measurement exists. Measuring sync needs a known flash and beep,
    /// which ordinary streams do not have, so the app has nothing honest to show.
    /// </summary>
    public bool HasSyncStatus => _channel.MeasuredSkewMs is not null;

    public string MonitorName => $"Monitor {Name.ToLowerInvariant()}";
    public string MonitorHelp => HeadphoneMonitor.DescribeToggle(Name.ToLowerInvariant());

    public bool IsMonitored
    {
        get => _monitored;
        set
        {
            _channel.MonitoringEnabled = value;
            if (Set(ref _monitored, value)) _monitorChanged();
        }
    }

    public bool ReduceNoise
    {
        get => _channel.NoiseReductionEnabled;
        set { _channel.NoiseReductionEnabled = value; Raise(); }
    }

    public bool ClearerVoice
    {
        get => _channel.EqEnabled;
        set { _channel.EqEnabled = value; Raise(); }
    }

    public bool EvenOutVolume
    {
        get => _channel.CompressorEnabled;
        set { _channel.CompressorEnabled = value; Raise(); }
    }

    /// <summary>Keeps what was typed; the engine gets the value held within its limits.</summary>
    public string DelayText
    {
        get => _delayText;
        set
        {
            if (!Set(ref _delayText, value ?? string.Empty)) return;
            if (int.TryParse(_delayText, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var ms))
            {
                _channel.ManualSyncOffsetMs = ms;
            }
            else if (_delayText.Trim().Length == 0)
            {
                _channel.ManualSyncOffsetMs = 0;
            }

            Raise(nameof(DelayNote));
        }
    }

    public string DelayNote
    {
        get
        {
            var applied = (int)Math.Round(_channel.ManualSyncOffsetMs);
            var valid = _delayText.Trim().Length == 0
                || (int.TryParse(_delayText, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var ms) && ms == applied);
            return valid ? string.Empty : $"Using {applied} ms. Enter a number from {AudioMixerChannel.MinManualSyncOffsetMs} to {AudioMixerChannel.MaxManualSyncOffsetMs}.";
        }
    }

    internal void Refresh()
    {
        Set(ref _meter, Math.Clamp(Math.Round(_channel.PeakLevel * 100), 0, 100), nameof(Meter));
        Set(ref _volume, ReadVolume(), nameof(Volume));
        if (Set(ref _muted, _channel.IsMuted, nameof(IsMuted))) Raise(nameof(MuteLabel));
        if (Set(ref _sync, ReadSync(), nameof(SyncStatus))) Raise(nameof(HasSyncStatus));
        Set(ref _monitored, _channel.MonitoringEnabled, nameof(IsMonitored));
    }

    private double ReadVolume() => Math.Round(_channel.Level * 100.0, 2);

    private string ReadSync() => AudioMixerChannel.FormatSyncStatus(Name, _channel.MeasuredSkewMs);
}
