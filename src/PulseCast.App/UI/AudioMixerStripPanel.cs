using System.Drawing;
using System.Windows.Forms;
using PulseCast.App.Capture;

namespace PulseCast.App.UI;

/// <summary>
/// Slim Milestone 4.1 mixer strip: plain Mic / Desktop audio with level, mute,
/// optional monitoring, and filters off until asked. Not a new workspace.
/// </summary>
public sealed class AudioMixerStripPanel : Panel
{
    private readonly AudioMixer _mixer;
    private readonly ChannelRow _micRow;
    private readonly ChannelRow _desktopRow;
    private readonly Label _honestyLabel = new();
    private readonly Label _titleLabel = new();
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

    public void ApplyTheme(Color surface, Color elevated, Color foreground, Color muted, Color input, Color border)
    {
        BackColor = surface;
        ForeColor = foreground;
        _titleLabel.ForeColor = muted;
        _honestyLabel.ForeColor = muted;
        foreach (var row in new[] { _micRow, _desktopRow })
        {
            row.ApplyTheme(elevated, foreground, muted, input, border);
        }
    }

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
            RowCount = 4,
            Margin = new Padding(0),
            Tag = "surface"
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        _titleLabel.Text = "AUDIO MIXER";
        _titleLabel.Name = "audioMixerTitleLabel";
        _titleLabel.AutoSize = true;
        _titleLabel.Font = new Font(Font, FontStyle.Bold);
        _titleLabel.Tag = "muted";
        _titleLabel.Margin = new Padding(0, 6, 0, 4);

        _honestyLabel.Name = "audioMixerHonestyLabel";
        _honestyLabel.AutoSize = true;
        _honestyLabel.MaximumSize = new Size(360, 0);
        _honestyLabel.Tag = "muted";
        _honestyLabel.Margin = new Padding(0, 4, 0, 0);
        _honestyLabel.Text = _mixer.MultiSourceRoutingHonesty + " " + _mixer.MonitoringHonesty + " " + _mixer.MeterHonesty;

        layout.Controls.Add(_titleLabel, 0, 0);
        layout.Controls.Add(_micRow.Root, 0, 1);
        layout.Controls.Add(_desktopRow.Root, 0, 2);
        layout.Controls.Add(_honestyLabel, 0, 3);
        Controls.Add(layout);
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
        private readonly TrackBar _levelBar = new();
        private readonly ProgressBar _meter = new();
        private readonly CheckBox _muteBox = new();
        private readonly CheckBox _monitorBox = new();
        private readonly CheckBox _noiseBox = new();
        private readonly CheckBox _eqBox = new();
        private readonly CheckBox _compBox = new();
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
                RowCount = 3,
                Margin = new Padding(0, 0, 0, 6),
                Tag = "surface"
            };
            Root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            Root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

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
            _monitorBox.Text = "Monitor (mark only)";
            _monitorBox.AutoSize = true;
            _monitorBox.Dock = DockStyle.Fill;
            _monitorBox.AccessibleName = "Monitor " + channel.PlainName;
            _monitorBox.AccessibleDescription =
                "Marks " + channel.PlainName + " for local listen. Headphone and speaker playback is not wired yet.";
            var monitorTip = new ToolTip();
            monitorTip.SetToolTip(
                _monitorBox,
                "Mark only — headphone and speaker playback is not wired yet.");
            _monitorBox.CheckedChanged += (_, _) =>
            {
                if (_suppress) return;
                _channel.MonitoringEnabled = _monitorBox.Checked;
            };

            top.Controls.Add(_nameLabel, 0, 0);
            top.Controls.Add(_levelBar, 1, 0);
            top.Controls.Add(_muteBox, 2, 0);
            top.Controls.Add(_monitorBox, 3, 0);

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
            _noiseBox.CheckedChanged += (_, _) =>
            {
                if (_suppress) return;
                _channel.NoiseReductionEnabled = _noiseBox.Checked;
            };

            _eqBox.Name = namePrefix + "MixerEqCheckBox";
            _eqBox.Text = "EQ";
            _eqBox.AutoSize = true;
            _eqBox.AccessibleName = "EQ on " + channel.PlainName;
            _eqBox.CheckedChanged += (_, _) =>
            {
                if (_suppress) return;
                _channel.EqEnabled = _eqBox.Checked;
            };

            _compBox.Name = namePrefix + "MixerCompressorCheckBox";
            _compBox.Text = "Compressor";
            _compBox.AutoSize = true;
            _compBox.AccessibleName = "Compressor on " + channel.PlainName;
            _compBox.CheckedChanged += (_, _) =>
            {
                if (_suppress) return;
                _channel.CompressorEnabled = _compBox.Checked;
            };

            filters.Controls.Add(_noiseBox);
            filters.Controls.Add(_eqBox);
            filters.Controls.Add(_compBox);

            Root.Controls.Add(top, 0, 0);
            Root.Controls.Add(_meter, 0, 1);
            Root.Controls.Add(filters, 0, 2);
            SyncFromModel();
        }

        public TableLayoutPanel Root { get; }

        public void RefreshMeter()
        {
            var value = (int)Math.Clamp(Math.Round(_channel.PeakLevel * 100), 0, 100);
            if (_meter.Value != value)
            {
                _meter.Value = value;
            }
        }

        public void ApplyTheme(Color elevated, Color foreground, Color muted, Color input, Color border)
        {
            _nameLabel.ForeColor = muted;
            _muteBox.ForeColor = foreground;
            _monitorBox.ForeColor = foreground;
            _noiseBox.ForeColor = foreground;
            _eqBox.ForeColor = foreground;
            _compBox.ForeColor = foreground;
            _levelBar.BackColor = input;
            _meter.BackColor = elevated;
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
            }
            finally
            {
                _suppress = false;
            }
        }
    }
}
