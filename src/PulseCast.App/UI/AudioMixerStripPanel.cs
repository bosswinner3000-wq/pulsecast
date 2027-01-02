using System.Drawing;
using System.Windows.Forms;
using PulseCast.App.Capture;

namespace PulseCast.App.UI;

/// <summary>
/// Slim Milestone 4.1/4.2 mixer strip: plain Mic / Desktop audio with level, mute,
/// optional monitoring, filters off until asked, sync status, and Advanced manual offset.
/// Not a new workspace.
/// </summary>
public sealed class AudioMixerStripPanel : Panel
{
    private readonly AudioMixer _mixer;
    private readonly ChannelRow _micRow;
    private readonly ChannelRow _desktopRow;
    private readonly Label _honestyLabel = new();
    private readonly Label _titleLabel = new();
    private readonly CheckBox _advancedBox = new();
    private readonly Panel _advancedPanel = new();
    private readonly FlowLayoutPanel _monitorPanel = new();
    private readonly ComboBox _monitorDeviceBox = new();
    private readonly Label _monitorStatusLabel = new();
    private bool _monitorShown;
    private bool _loadingMonitorDevices;
    private System.Windows.Forms.Timer? _meterTimer;

    public AudioMixerStripPanel(AudioMixer mixer)
    {
        _mixer = mixer ?? throw new ArgumentNullException(nameof(mixer));
        Name = "audioMixerStripPanel";
        Tag = "surface";
        Padding = new Padding(0, 4, 0, 0);
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        _micRow = new ChannelRow(_mixer.Microphone, "mic");
        _desktopRow = new ChannelRow(_mixer.Desktop, "desktop");
        BuildUi();
        HandleCreated += (_, _) => StartMeterTimer();
        HandleDestroyed += (_, _) => StopMeterTimer();
    }

    public void ApplyTheme(ThemeColors theme)
    {
        BackColor = theme.Surface;
        ForeColor = theme.Foreground;
        AppTheme.ApplyToControl(this, theme);
        foreach (var row in new[] { _micRow, _desktopRow })
        {
            row.ApplyTheme(theme);
        }
    }

    public void ApplyTheme(Color surface, Color elevated, Color foreground, Color muted, Color input, Color border)
        => ApplyTheme(new ThemeColors(
            Background: surface,
            Surface: surface,
            Elevated: elevated,
            Foreground: foreground,
            Muted: muted,
            Accent: AppTheme.Dark.Accent,
            AccentText: AppTheme.Dark.AccentText,
            Input: input,
            Border: border,
            Preview: surface,
            Danger: AppTheme.Dark.Danger,
            DangerText: AppTheme.Dark.DangerText,
            Live: AppTheme.Dark.Live,
            LiveText: AppTheme.Dark.LiveText));

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            StopMeterTimer();
        }

        base.Dispose(disposing);
    }

    private void BuildUi()
    {
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 7,
            Margin = new Padding(0),
            Tag = "surface"
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        for (var i = 0; i < 7; i++)
        {
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        }

        _titleLabel.Text = "Mixer";
        _titleLabel.Font = new Font(AppTheme.FontFamily, 9F, FontStyle.Bold, GraphicsUnit.Point);
        _titleLabel.Name = "audioMixerTitleLabel";
        _titleLabel.AutoSize = true;
        _titleLabel.Tag = "heading";
        _titleLabel.AccessibleName = "Mixer";
        _titleLabel.Margin = new Padding(0, 6, 0, 4);

        _honestyLabel.Name = "audioMixerHonestyLabel";
        _honestyLabel.AutoSize = true;
        _honestyLabel.MaximumSize = new Size(360, 0);
        _honestyLabel.Tag = "muted";
        _honestyLabel.Margin = new Padding(0, 4, 0, 0);
        _honestyLabel.Text = _mixer.MultiSourceRoutingHonesty
            + " " + _mixer.MonitoringHonesty
            + " " + _mixer.MeterHonesty
            + " " + _mixer.DeepVstHonesty
            + " " + _mixer.SyncHonesty;

        _advancedBox.Name = "audioMixerAdvancedCheckBox";
        _advancedBox.Text = "Advanced";
        _advancedBox.AutoSize = true;
        _advancedBox.Margin = new Padding(0, 6, 0, 2);
        _advancedBox.AccessibleName = "Advanced audio sync";
        _advancedBox.AccessibleDescription = "Show manual sync offset per source.";
        _advancedBox.CheckedChanged += (_, _) =>
        {
            _advancedPanel.Visible = _advancedBox.Checked;
        };

        _advancedPanel.Name = "audioMixerAdvancedPanel";
        _advancedPanel.Dock = DockStyle.Top;
        _advancedPanel.AutoSize = true;
        _advancedPanel.Visible = false;
        _advancedPanel.Tag = "surface";
        _advancedPanel.Margin = new Padding(0, 0, 0, 4);

        var advancedLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 2,
            Margin = new Padding(0),
            Tag = "surface"
        };
        advancedLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        advancedLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        advancedLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        advancedLayout.Controls.Add(_micRow.AdvancedRoot, 0, 0);
        advancedLayout.Controls.Add(_desktopRow.AdvancedRoot, 0, 1);
        _advancedPanel.Controls.Add(advancedLayout);

        layout.Controls.Add(_titleLabel, 0, 0);
        layout.Controls.Add(_micRow.Root, 0, 1);
        layout.Controls.Add(_desktopRow.Root, 0, 2);
        BuildMonitorPanel();
        layout.Controls.Add(_monitorPanel, 0, 3);
        layout.Controls.Add(_advancedBox, 0, 4);
        layout.Controls.Add(_advancedPanel, 0, 5);
        layout.Controls.Add(_honestyLabel, 0, 6);
        Controls.Add(layout);
    }

    private void BuildMonitorPanel()
    {
        _monitorPanel.Name = "audioMixerMonitorPanel";
        _monitorPanel.Dock = DockStyle.Top;
        _monitorPanel.AutoSize = true;
        _monitorPanel.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        _monitorPanel.FlowDirection = FlowDirection.TopDown;
        _monitorPanel.WrapContents = false;
        _monitorPanel.Margin = new Padding(0, 0, 0, 4);
        _monitorPanel.Tag = "surface";

        _monitorDeviceBox.Name = "audioMixerMonitorDeviceBox";
        _monitorDeviceBox.DropDownStyle = ComboBoxStyle.DropDownList;
        _monitorDeviceBox.Width = 300;
        _monitorDeviceBox.Tag = "input";
        _monitorDeviceBox.AccessibleName = HeadphoneMonitor.DeviceLabel;
        _monitorDeviceBox.AccessibleDescription = "Playback device for monitored audio.";
        _monitorDeviceBox.SelectedIndexChanged += (_, _) =>
        {
            if (!_loadingMonitorDevices && _monitorDeviceBox.SelectedItem is MonitorDeviceChoice item)
            {
                _mixer.Monitor.DeviceId = item.Id;
            }
        };

        _monitorDeviceBox.DropDown += (_, _) => LoadMonitorDevices();

        _monitorStatusLabel.Name = "audioMixerMonitorStatusLabel";
        _monitorStatusLabel.AutoSize = true;
        _monitorStatusLabel.MaximumSize = new Size(360, 0);
        _monitorStatusLabel.Tag = "muted";
        _monitorStatusLabel.Margin = new Padding(0, 2, 0, 0);

        _monitorPanel.Controls.Add(new Label { Text = HeadphoneMonitor.DeviceLabel, AutoSize = true, Tag = "muted", Margin = new Padding(0, 0, 0, 2) });
        _monitorPanel.Controls.Add(_monitorDeviceBox);
        _monitorPanel.Controls.Add(_monitorStatusLabel);
        _monitorPanel.Visible = false;
        _micRow.MonitorChanged += RefreshMonitor;
        _desktopRow.MonitorChanged += RefreshMonitor;
        RefreshMonitor();
    }

    private void RefreshMonitor()
    {
        var monitor = _mixer.Monitor;
        if (!monitor.IsRequested)
        {
            _monitorPanel.Visible = false;
            _monitorShown = false;
            return;
        }

        if (!_monitorShown)
        {
            _monitorShown = true;
            LoadMonitorDevices();
            _monitorPanel.Visible = true;
        }

        var status = monitor.Status;
        if (!string.Equals(_monitorStatusLabel.Text, status, StringComparison.Ordinal))
        {
            _monitorStatusLabel.Text = status;
        }
    }

    private void LoadMonitorDevices()
    {
        var chosen = _mixer.Monitor.DeviceId;
        var choices = _mixer.Monitor.ListChoices();
        _loadingMonitorDevices = true;
        try
        {
            _monitorDeviceBox.Items.Clear();
            foreach (var choice in choices)
            {
                var index = _monitorDeviceBox.Items.Add(choice);
                if (string.Equals(choice.Id, chosen, StringComparison.OrdinalIgnoreCase))
                {
                    _monitorDeviceBox.SelectedIndex = index;
                }
            }
        }
        finally
        {
            _loadingMonitorDevices = false;
        }
    }

    private void StartMeterTimer()
    {
        if (_meterTimer is not null)
        {
            return;
        }

        _meterTimer = new System.Windows.Forms.Timer { Interval = 100 };
        _meterTimer.Tick += (_, _) =>
        {
            _micRow.RefreshMeter();
            _desktopRow.RefreshMeter();
            _micRow.RefreshSyncStatus();
            _desktopRow.RefreshSyncStatus();
            RefreshMonitor();
        };
        _meterTimer.Start();
    }

    private void StopMeterTimer()
    {
        _meterTimer?.Stop();
        _meterTimer?.Dispose();
        _meterTimer = null;
    }

    private sealed class ChannelRow
    {
        private readonly AudioMixerChannel _channel;
        private readonly Label _nameLabel = new();
        private readonly Label _syncStatusLabel = new();
        private readonly TrackBar _levelBar = new();
        private readonly ProgressBar _meter = new();
        private readonly CheckBox _muteBox = new();
        private readonly CheckBox _monitorBox = new();
        private readonly CheckBox _noiseBox = new();
        private readonly CheckBox _eqBox = new();
        private readonly CheckBox _compBox = new();
        private readonly Label _offsetLabel = new();
        private readonly NumericUpDown _offsetBox = new();
        private bool _suppress;

        public ChannelRow(AudioMixerChannel channel, string namePrefix)
        {
            _channel = channel;
            Root = new TableLayoutPanel
            {
                Name = namePrefix + "MixerRow",
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                RowCount = 4,
                Margin = new Padding(0, 0, 0, 6),
                Tag = "surface"
            };
            Root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            for (var i = 0; i < 4; i++)
            {
                Root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            }

            var top = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 4,
                RowCount = 1,
                Margin = new Padding(0),
                Tag = "surface"
            };
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 108F));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 64F));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 148F));

            _nameLabel.Text = channel.PlainName;
            _nameLabel.Name = namePrefix + "MixerNameLabel";
            _nameLabel.Dock = DockStyle.Fill;
            _nameLabel.TextAlign = ContentAlignment.MiddleLeft;
            _nameLabel.Tag = "muted";

            _levelBar.Name = namePrefix + "MixerLevelBar";
            _levelBar.Dock = DockStyle.Fill;
            _levelBar.Minimum = 0;
            _levelBar.Maximum = 100;
            _levelBar.TickStyle = TickStyle.None;
            _levelBar.Value = (int)Math.Round(channel.Level * 100);
            _levelBar.AccessibleName = channel.PlainName + " level";
            _levelBar.AccessibleDescription = "Volume level for " + channel.PlainName + " from 0 to 100 percent.";
            _levelBar.ValueChanged += (_, _) =>
            {
                if (_suppress) return;
                _channel.Level = _levelBar.Value / 100f;
            };

            _muteBox.Name = namePrefix + "MixerMuteCheckBox";
            _muteBox.Text = "Mute";
            _muteBox.AutoSize = true;
            _muteBox.Dock = DockStyle.Fill;
            _muteBox.AccessibleName = "Mute " + channel.PlainName;
            _muteBox.CheckedChanged += (_, _) =>
            {
                if (_suppress) return;
                _channel.IsMuted = _muteBox.Checked;
            };

            _monitorBox.Name = namePrefix + "MixerMonitorCheckBox";
            _monitorBox.Text = HeadphoneMonitor.ToggleLabel;
            _monitorBox.AutoSize = true;
            _monitorBox.Dock = DockStyle.Fill;
            _monitorBox.AccessibleName = "Monitor " + channel.PlainName;
            _monitorBox.AccessibleDescription = HeadphoneMonitor.DescribeToggle(channel.PlainName);
            var monitorTip = new ToolTip();
            monitorTip.SetToolTip(_monitorBox, _monitorBox.AccessibleDescription);
            _monitorBox.CheckedChanged += (_, _) =>
            {
                if (_suppress) return;
                _channel.MonitoringEnabled = _monitorBox.Checked;
                MonitorChanged?.Invoke();
            };

            top.Controls.Add(_nameLabel, 0, 0);
            top.Controls.Add(_levelBar, 1, 0);
            top.Controls.Add(_muteBox, 2, 0);
            top.Controls.Add(_monitorBox, 3, 0);

            _syncStatusLabel.Name = namePrefix + "MixerSyncStatusLabel";
            _syncStatusLabel.AutoSize = true;
            _syncStatusLabel.MaximumSize = new Size(360, 0);
            _syncStatusLabel.Tag = "muted";
            _syncStatusLabel.Margin = new Padding(0, 2, 0, 0);
            _syncStatusLabel.AccessibleName = channel.PlainName + " sync status";
            _syncStatusLabel.AccessibleDescription =
                channel.PlainName + " sync status. Stays at Not measured yet until a measured skew value is supplied; live A/V drift is not wired into this strip.";
            _syncStatusLabel.Text = channel.SyncStatusPlain;

            _meter.Name = namePrefix + "MixerMeter";
            _meter.Dock = DockStyle.Top;
            _meter.Height = 10;
            _meter.Minimum = 0;
            _meter.Maximum = 100;
            _meter.Style = ProgressBarStyle.Continuous;
            _meter.AccessibleName = channel.PlainName + " level meter";
            _meter.AccessibleDescription =
                channel.PlainName + " peak meter. Stays at zero until capture is processing audio, and drops back to zero when chunks stop.";

            var filters = new FlowLayoutPanel
            {
                Name = namePrefix + "MixerFiltersPanel",
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = true,
                Margin = new Padding(0, 2, 0, 0),
                Tag = "surface"
            };

            _noiseBox.Name = namePrefix + "MixerNoiseCheckBox";
            _noiseBox.Text = "Reduce noise";
            _noiseBox.AutoSize = true;
            _noiseBox.AccessibleName = "Reduce noise on " + channel.PlainName;
            _noiseBox.AccessibleDescription =
                "Built-in soft gate on the mix path for " + channel.PlainName + ". Off until asked.";
            _noiseBox.CheckedChanged += (_, _) =>
            {
                if (_suppress) return;
                _channel.NoiseReductionEnabled = _noiseBox.Checked;
            };

            _eqBox.Name = namePrefix + "MixerEqCheckBox";
            _eqBox.Text = "EQ";
            _eqBox.AutoSize = true;
            _eqBox.AccessibleName = "EQ on " + channel.PlainName;
            _eqBox.AccessibleDescription =
                "Built-in presence EQ on the mix path for " + channel.PlainName + ". Off until asked.";
            _eqBox.CheckedChanged += (_, _) =>
            {
                if (_suppress) return;
                _channel.EqEnabled = _eqBox.Checked;
            };

            _compBox.Name = namePrefix + "MixerCompressorCheckBox";
            _compBox.Text = "Compressor";
            _compBox.AutoSize = true;
            _compBox.AccessibleName = "Compressor on " + channel.PlainName;
            _compBox.AccessibleDescription =
                "Built-in peak compressor on the mix path for " + channel.PlainName + ". Off until asked.";
            _compBox.CheckedChanged += (_, _) =>
            {
                if (_suppress) return;
                _channel.CompressorEnabled = _compBox.Checked;
            };

            filters.Controls.Add(_noiseBox);
            filters.Controls.Add(_eqBox);
            filters.Controls.Add(_compBox);

            Root.Controls.Add(top, 0, 0);
            Root.Controls.Add(_syncStatusLabel, 0, 1);
            Root.Controls.Add(_meter, 0, 2);
            Root.Controls.Add(filters, 0, 3);

            AdvancedRoot = new TableLayoutPanel
            {
                Name = namePrefix + "MixerAdvancedRow",
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 2,
                RowCount = 1,
                Margin = new Padding(0, 2, 0, 2),
                Tag = "surface"
            };
            AdvancedRoot.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            AdvancedRoot.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 100F));

            _offsetLabel.Text = channel.PlainName + " sync offset (ms, delay only)";
            _offsetLabel.Name = namePrefix + "MixerSyncOffsetLabel";
            _offsetLabel.AutoSize = true;
            _offsetLabel.MaximumSize = new Size(360, 0);
            _offsetLabel.Dock = DockStyle.Fill;
            _offsetLabel.TextAlign = ContentAlignment.MiddleLeft;
            _offsetLabel.Tag = "muted";

            _offsetBox.Name = namePrefix + "MixerSyncOffsetBox";
            _offsetBox.Minimum = (decimal)AudioMixerChannel.MinManualSyncOffsetMs;
            _offsetBox.Maximum = (decimal)AudioMixerChannel.MaxManualSyncOffsetMs;
            _offsetBox.DecimalPlaces = 0;
            _offsetBox.Increment = 1;
            _offsetBox.Dock = DockStyle.Fill;
            _offsetBox.Tag = "input";
            _offsetBox.AccessibleName = channel.PlainName + " manual sync offset";
            _offsetBox.AccessibleDescription =
                "Manual sync offset in milliseconds. Positive delays this source. Negative can only pull earlier when compensation delay is already applied. This is not hardware clock sync.";
            _offsetBox.ValueChanged += (_, _) =>
            {
                if (_suppress) return;
                _channel.ManualSyncOffsetMs = (double)_offsetBox.Value;
            };

            AdvancedRoot.Controls.Add(_offsetLabel, 0, 0);
            AdvancedRoot.Controls.Add(_offsetBox, 1, 0);

            SyncFromModel();
        }

        public event Action? MonitorChanged;

        public TableLayoutPanel Root { get; }
        public TableLayoutPanel AdvancedRoot { get; }

        public void RefreshMeter()
        {
            var value = (int)Math.Clamp(Math.Round(_channel.PeakLevel * 100), 0, 100);
            if (_meter.Value != value)
            {
                _meter.Value = value;
            }
        }

        public void RefreshSyncStatus()
        {
            var text = _channel.SyncStatusPlain;
            if (!string.Equals(_syncStatusLabel.Text, text, StringComparison.Ordinal))
            {
                _syncStatusLabel.Text = text;
            }
        }

        public void ApplyTheme(ThemeColors theme)
        {
            AppTheme.ApplyToControl(Root, theme);
            AppTheme.ApplyToControl(AdvancedRoot, theme);
            AppTheme.StyleTrackBar(_levelBar, theme);
            AppTheme.StyleMeter(_meter, theme);
            AppTheme.StyleInput(_offsetBox, theme);
            foreach (var box in new[] { _muteBox, _monitorBox, _noiseBox, _eqBox, _compBox })
            {
                AppTheme.StyleCheckBox(box, theme);
            }
        }

        private void SyncFromModel()
        {
            _suppress = true;
            try
            {
                _levelBar.Value = (int)Math.Round(_channel.Level * 100);
                _muteBox.Checked = _channel.IsMuted;
                _monitorBox.Checked = _channel.MonitoringEnabled;
                _noiseBox.Checked = _channel.NoiseReductionEnabled;
                _eqBox.Checked = _channel.EqEnabled;
                _compBox.Checked = _channel.CompressorEnabled;
                _offsetBox.Value = (decimal)_channel.ManualSyncOffsetMs;
                _syncStatusLabel.Text = _channel.SyncStatusPlain;
            }
            finally
            {
                _suppress = false;
            }
        }
    }
}
