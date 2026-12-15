using System.Drawing;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Windows.Forms;
using PulseCast.App.Capture;
using PulseCast.App.Capture.Camera;
using PulseCast.App.Capture.Phone;
using PulseCast.App.Capture.Wasapi;
using PulseCast.App.Capture.Wgc;
using PulseCast.App.Models;
using PulseCast.App.Services;
using PulseCast.App.UI;
using PulseCast.App.Validation;
using Windows.Graphics.Capture;

namespace PulseCast.App;

public class MainForm : Form
{
    private static readonly ThemeColors DarkTheme = new(
        Background: Color.FromArgb(17, 24, 31),
        Surface: Color.FromArgb(25, 35, 44),
        Elevated: Color.FromArgb(33, 46, 57),
        Foreground: Color.FromArgb(235, 242, 246),
        Muted: Color.FromArgb(157, 174, 185),
        Accent: Color.FromArgb(51, 211, 192),
        AccentText: Color.FromArgb(8, 34, 35),
        Input: Color.FromArgb(15, 23, 30),
        Border: Color.FromArgb(54, 71, 83),
        Preview: Color.FromArgb(11, 17, 22));

    private static readonly ThemeColors LightTheme = new(
        Background: Color.FromArgb(241, 246, 247),
        Surface: Color.FromArgb(255, 255, 255),
        Elevated: Color.FromArgb(232, 240, 242),
        Foreground: Color.FromArgb(22, 39, 45),
        Muted: Color.FromArgb(87, 107, 116),
        Accent: Color.FromArgb(0, 126, 119),
        AccentText: Color.FromArgb(255, 255, 255),
        Input: Color.FromArgb(248, 251, 251),
        Border: Color.FromArgb(205, 219, 222),
        Preview: Color.FromArgb(232, 239, 241));

    private readonly Dictionary<(float Size, bool Bold), Font> _fontCache = new();
    private readonly StreamService _streamService = new();
    private readonly TableLayoutPanel _root = new();
    private readonly Button _themeButton = new();
    private readonly Label _sessionStatus = new();
    private readonly Label _activityLabel = new();
    private readonly Label _sessionBadge = new();
    private readonly Label _footerLabel = new();
    private readonly Button _startButton = new();
    private readonly Button _stopButton = new();
    private ComboBox _destinationBox = null!;
    private Label _destinationLabel = null!;
    private Label _urlLabel = null!;
    private Label _destinationHonestyLabel = null!;
    private TextBox _urlBox = null!;
    private TextBox _keyBox = null!;
    private Label _alsoSendToLabel = null!;
    private ComboBox _alsoSendToBox = null!;
    private Label _alsoHonestyLabel = null!;
    private Label _alsoUrlLabel = null!;
    private TextBox _alsoUrlBox = null!;
    private Label _alsoKeyLabel = null!;
    private TextBox _alsoKeyBox = null!;
    private Label _primaryLaneStatusLabel = null!;
    private Label _alsoLaneStatusLabel = null!;
    private CheckBox _saveACopyToggle = null!;
    private TextBox _recordPathBox = null!;
    private CheckBox _settingsAdvancedToggle = null!;
    private Panel _settingsAdvancedPanel = null!;
    private CheckBox _replayBufferToggle = null!;
    private NumericUpDown _replaySecondsBox = null!;
    private CheckBox _virtualCameraToggle = null!;
    private CheckBox _studioModeToggle = null!;
    private ComboBox _studioTransitionBox = null!;
    private TextBox _hotkeyGoLiveBox = null!;
    private TextBox _hotkeyStopBox = null!;
    private TextBox _hotkeyMuteBox = null!;
    private TextBox _hotkeyLayoutBox = null!;
    private Label _replayStudioHonestyLabel = null!;
    private HotkeyDispatcher? _hotkeyDispatcher;
    private ComboBox _encoderBox = null!;
    private NumericUpDown _bitrateBox = null!;
    private ComboBox _inputKindBox = null!;
    private ComboBox _micBox = null!;
    private ComboBox _loopbackBox = null!;
    private ComboBox _cameraBox = null!;
    private ComboBox _cameraModeBox = null!;
    private Label _cameraHonestyLabel = null!;
    private Button _useMyPhoneButton = null!;
    private Label _phonePairingLabel = null!;
    private PhonePairingSession? _phonePairing;
    private Button _pulseCastRemoteButton = null!;
    private Label _remotePairingLabel = null!;
    private LocalControlSurface? _localControl;
    private LocalLanControlRouter? _lanRouter;
    private readonly LoadWarningHolder _loadWarning = new();
    private Label _captureSourceLabel = null!;
    private Button _pickSourceButton = null!;
    private Button _privacyOffButton = null!;
    private HonestPreviewSurface _previewSurface = null!;
    private LayerInspectorPanel _layerInspector = null!;
    private AudioMixerStripPanel _audioMixerStrip = null!;
    private CheckBox _verticalToggle = null!;
    private Label _verticalHonestyLabel = null!;
    private ComboBox _layoutBox = null!;
    private Label _layoutHonestyLabel = null!;
    private bool _suppressLayoutUi;
    private bool _suppressCameraUi;
    private bool _suppressDestinationUi;
    private bool _suppressAlsoSendToUi;
    private GraphicsCaptureItem? _selectedCaptureItem;
    private string? _selectedCaptureName;
    private bool _isLightTheme;
    private bool _startRequested;
    private int _uiGeneration;

    public MainForm()
    {
        Text = "PulseCast";
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(880, 640);
        AutoScroll = true;
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = GetCachedFont(9F, bold: false);
        DoubleBuffered = true;
        KeyPreview = true;
        BackColor = DarkTheme.Background;
        ForeColor = DarkTheme.Foreground;
        ClampInitialSizeToWorkingArea(new Size(1100, 760));

        _root.Dock = DockStyle.Fill;
        _root.BackColor = DarkTheme.Background;
        _root.Padding = new Padding(22);
        _root.ColumnCount = 1;
        _root.RowCount = 4;
        _root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        _root.RowStyles.Add(new RowStyle(SizeType.Absolute, 64F));
        // Milestone 2.1: preview is the dominant region; settings/session orbit below.
        // STREAM SETTINGS keeps AutoScroll so Pick/Privacy remain reachable on short heights.
        _root.RowStyles.Add(new RowStyle(SizeType.Percent, 62F));
        _root.RowStyles.Add(new RowStyle(SizeType.Percent, 24F));
        _root.RowStyles.Add(new RowStyle(SizeType.Percent, 14F));
        _root.Tag = "background";

        _root.Controls.Add(BuildHeader(), 0, 0);
        _root.Controls.Add(BuildPreviewCard(), 0, 1);
        _root.Controls.Add(BuildWorkspace(), 0, 2);
        _root.Controls.Add(BuildActivityCard(), 0, 3);
        Controls.Add(_root);

        LoadPreferencesIntoUi();
        WireValidation();
        _streamService.StatusChanged += OnStreamStatusChanged;
        FormClosing += OnFormClosingStopStream;

        ApplyTheme();
        RefreshValidation();
        Shown += OnShownEnsurePickVisible;
        Shown += OnShownRefreshEncoderLabels;
        Resize += (_, _) =>
        {
            EnsurePickButtonVisibleInSettingsCard();
            EnsureSessionButtonsVisible();
        };
    }

    private void OnShownEnsurePickVisible(object? sender, EventArgs e)
    {
        Shown -= OnShownEnsurePickVisible;
        EnsurePickButtonVisibleInSettingsCard();
        EnsureSessionButtonsVisible();
    }

    private async void OnShownRefreshEncoderLabels(object? sender, EventArgs e)
    {
        Shown -= OnShownRefreshEncoderLabels;
        try
        {
            if (!FfmpegLocator.TryResolve(_streamService.FfmpegPath, out var ffmpegPath))
            {
                return;
            }

            var probe = new FfmpegProbe();
            var result = await probe
                .ProbeAsync(ffmpegPath, CancellationToken.None, verifyHardwareRuntime: true)
                .ConfigureAwait(true);
            if (!string.IsNullOrWhiteSpace(result.Failure))
            {
                return;
            }

            ApplyAdvertisedEncoderLabels(EncoderSelectionPolicy.AdvertisedLabels(result));
        }
        catch
        {
            // Keep the full catalog if discovery fails; Start still probes again.
        }
    }

    private void ApplyAdvertisedEncoderLabels(IReadOnlyList<string> labels)
    {
        if (labels.Count == 0)
        {
            return;
        }

        var previous = EncoderLabels.NormalizeSaved(_encoderBox.Text);
        _encoderBox.BeginUpdate();
        try
        {
            _encoderBox.Items.Clear();
            foreach (var label in labels)
            {
                _encoderBox.Items.Add(label);
            }

            var index = -1;
            for (var i = 0; i < _encoderBox.Items.Count; i++)
            {
                if (string.Equals(_encoderBox.Items[i]?.ToString(), previous, StringComparison.OrdinalIgnoreCase))
                {
                    index = i;
                    break;
                }
            }

            if (index < 0)
            {
                for (var i = 0; i < _encoderBox.Items.Count; i++)
                {
                    if (string.Equals(_encoderBox.Items[i]?.ToString(), EncoderLabels.X264, StringComparison.OrdinalIgnoreCase))
                    {
                        index = i;
                        break;
                    }
                }
            }

            _encoderBox.SelectedIndex = index >= 0 ? index : 0;
        }
        finally
        {
            _encoderBox.EndUpdate();
        }

        RefreshValidation();
    }

    /// <summary>
    /// On short laptop heights the settings card scrolls; nudge just enough so
    /// Pick display / window is on-screen without jumping to the bottom.
    /// </summary>
    private void EnsurePickButtonVisibleInSettingsCard()
    {
        if (_pickSourceButton is null || _pickSourceButton.Parent?.Parent is not Panel card || !card.AutoScroll)
        {
            return;
        }

        card.PerformLayout();
        var pickInCard = card.RectangleToClient(_pickSourceButton.RectangleToScreen(_pickSourceButton.ClientRectangle));
        if (pickInCard.Bottom <= card.ClientSize.Height && pickInCard.Top >= 0)
        {
            return;
        }

        var overflow = pickInCard.Bottom - card.ClientSize.Height + 8;
        if (overflow > 0)
        {
            card.AutoScrollPosition = new Point(0, overflow);
        }
    }

    /// <summary>
    /// The session card is the short column under the large preview. Scroll just
    /// enough that Start and Stop stay reachable at 1100×760 and 880×640.
    /// </summary>
    private void EnsureSessionButtonsVisible()
    {
        if (_startButton.Parent?.Parent?.Parent is not Panel card || !card.AutoScroll)
        {
            return;
        }

        card.PerformLayout();
        var startInCard = card.RectangleToClient(_startButton.RectangleToScreen(_startButton.ClientRectangle));
        var stopInCard = card.RectangleToClient(_stopButton.RectangleToScreen(_stopButton.ClientRectangle));
        var top = Math.Min(startInCard.Top, stopInCard.Top);
        var bottom = Math.Max(startInCard.Bottom, stopInCard.Bottom);
        if (top >= 0 && bottom <= card.ClientSize.Height)
        {
            return;
        }

        var overflow = bottom - card.ClientSize.Height + 8;
        if (overflow > 0)
        {
            card.AutoScrollPosition = new Point(0, overflow);
        }
    }

    private bool _closeAfterStop;
    private bool _stopInProgress;

    private async void OnFormClosingStopStream(object? sender, FormClosingEventArgs e)
    {
        if (_closeAfterStop)
        {
            return;
        }

        // Always cancel while stop is in flight, including re-entrant X clicks.
        e.Cancel = true;
        if (_stopInProgress)
        {
            return;
        }

        _stopInProgress = true;
        try
        {
            await _streamService.StopAsync().ConfigureAwait(true);
        }
        catch
        {
            // Best-effort cleanup on close.
        }

        _closeAfterStop = true;
        if (!IsDisposed && IsHandleCreated)
        {
            BeginInvoke(Close);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            FormClosing -= OnFormClosingStopStream;
            _streamService.StatusChanged -= OnStreamStatusChanged;
            foreach (var font in _fontCache.Values)
            {
                font.Dispose();
            }

            _fontCache.Clear();
            try
            {
                _streamService.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
            catch
            {
                // Best-effort sync dispose so ffmpeg is not orphaned.
            }
        }

        base.Dispose(disposing);
    }

    private void ClampInitialSizeToWorkingArea(Size preferred)
    {
        var work = Screen.FromPoint(Cursor.Position).WorkingArea;
        var width = Math.Min(preferred.Width, Math.Max(MinimumSize.Width, work.Width - 24));
        var height = Math.Min(preferred.Height, Math.Max(MinimumSize.Height, work.Height - 24));
        Size = new Size(width, height);
    }

    private Control BuildHeader()
    {
        var header = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 1,
            Margin = new Padding(0, 0, 0, 12),
            BackColor = DarkTheme.Background,
            Tag = "background"
        };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 43F));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 35F));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 22F));
        header.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        var brand = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Margin = new Padding(0),
            Tag = "background"
        };
        brand.RowStyles.Add(new RowStyle(SizeType.Percent, 62F));
        brand.RowStyles.Add(new RowStyle(SizeType.Percent, 38F));

        var title = CreateLabel("PulseCast", "heading", 20F, bold: true);
        title.Dock = DockStyle.Fill;
        title.AutoSize = false;
        title.AutoEllipsis = true;
        title.TextAlign = ContentAlignment.MiddleLeft;
        title.Margin = new Padding(0);
        var subtitle = CreateLabel("NATIVE WINFORMS  ·  MILESTONE 1.3", "muted", 8F, bold: true);
        subtitle.Dock = DockStyle.Fill;
        subtitle.AutoSize = false;
        subtitle.TextAlign = ContentAlignment.MiddleLeft;
        subtitle.Margin = new Padding(1, 0, 0, 0);
        brand.Controls.Add(title, 0, 0);
        brand.Controls.Add(subtitle, 0, 1);

        var note = CreateLabel("WGC + WASAPI · CPU bridge · ephemeral key", "accent", 9F, bold: true);
        note.Dock = DockStyle.Fill;
        note.AutoSize = false;
        note.AutoEllipsis = true;
        note.TextAlign = ContentAlignment.MiddleCenter;
        note.Margin = new Padding(4, 0, 4, 0);

        _themeButton.Text = "Use light theme";
        _themeButton.Tag = "theme";
        _themeButton.Name = "themeButton";
        _themeButton.AccessibleName = "Switch color theme";
        _themeButton.AccessibleDescription = "Switch between dark and light appearance.";
        _themeButton.AutoSize = true;
        _themeButton.MinimumSize = new Size(150, 36);
        _themeButton.Anchor = AnchorStyles.Right | AnchorStyles.Top;
        _themeButton.Margin = new Padding(0, 4, 0, 0);
        _themeButton.TabIndex = 0;
        _themeButton.Click += (_, _) =>
        {
            _isLightTheme = !_isLightTheme;
            _themeButton.Text = _isLightTheme ? "Use dark theme" : "Use light theme";
            ApplyTheme();
        };

        header.Controls.Add(brand, 0, 0);
        header.Controls.Add(note, 1, 0);
        header.Controls.Add(_themeButton, 2, 0);
        return header;
    }

    private Control BuildPreviewCard()
    {
        var card = CreateCardPanel();
        card.Name = "mainPreviewCard";
        card.Margin = new Padding(0, 0, 0, 14);

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Tag = "surface"
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 28F));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        var header = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 4,
            RowCount = 1,
            Margin = new Padding(0),
            Tag = "surface"
        };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 22F));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 168F));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 78F));

        var sectionTitle = CreateLabel("PREVIEW", "muted", 9F, bold: true);
        sectionTitle.Dock = DockStyle.Fill;
        sectionTitle.AutoSize = false;
        sectionTitle.TextAlign = ContentAlignment.MiddleLeft;
        sectionTitle.Margin = new Padding(0);

        _layoutBox = new ComboBox
        {
            Name = "layoutComboBox",
            Dock = DockStyle.Fill,
            DropDownStyle = ComboBoxStyle.DropDownList,
            FlatStyle = FlatStyle.Flat,
            Margin = new Padding(4, 0, 4, 0),
            Tag = "input",
            AccessibleName = "Layout",
            AccessibleDescription = "Switch Screen, Screen and camera, or Camera. No collection manager."
        };
        foreach (var entry in NamedLayoutCatalog.Entries)
        {
            _layoutBox.Items.Add(entry);
        }

        _layoutBox.DisplayMember = nameof(NamedLayoutCatalog.Entry.DisplayName);
        _layoutBox.SelectedIndex = 0;
        _layoutBox.SelectedIndexChanged += OnLayoutSelectionChanged;

        _verticalToggle = new CheckBox
        {
            Name = "verticalCanvasToggle",
            Text = "Vertical",
            AutoSize = true,
            Dock = DockStyle.Fill,
            Margin = new Padding(8, 0, 8, 0),
            Tag = "muted",
            AccessibleName = "Vertical canvas",
            AccessibleDescription =
                "Show the portrait second canvas beside the large preview. Not Studio Mode."
        };
        _verticalToggle.CheckedChanged += OnVerticalToggleChanged;

        var availability = CreateLabel("WYSIWYG · LAYOUTS · SOURCES · VERTICAL · CAMERAS", "muted", 8F, bold: true);
        availability.Name = "previewAvailabilityLabel";
        availability.Dock = DockStyle.Fill;
        availability.AutoSize = false;
        availability.TextAlign = ContentAlignment.MiddleRight;
        availability.Margin = new Padding(0);

        header.Controls.Add(sectionTitle, 0, 0);
        header.Controls.Add(_layoutBox, 1, 0);
        header.Controls.Add(_verticalToggle, 2, 0);
        header.Controls.Add(availability, 3, 0);

        var previewStack = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Margin = new Padding(0, 10, 0, 0),
            Tag = "surface"
        };
        previewStack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        previewStack.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        previewStack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        previewStack.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        _previewSurface = new HonestPreviewSurface(
            _streamService.Preview,
            _streamService.Layers,
            _streamService.Vertical,
            _streamService.VerticalPreview)
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Padding = new Padding(18),
            Font = GetCachedFont(11F, bold: false)
        };

        _layoutHonestyLabel = CreateLabel(_streamService.Layouts.HonestyNote, "muted", 8F, bold: false);
        _layoutHonestyLabel.Name = "layoutHonestyLabel";
        _layoutHonestyLabel.Dock = DockStyle.Fill;
        _layoutHonestyLabel.AutoSize = true;
        _layoutHonestyLabel.Margin = new Padding(0, 6, 0, 0);

        _verticalHonestyLabel = CreateLabel(string.Empty, "muted", 8F, bold: false);
        _verticalHonestyLabel.Name = "verticalCanvasHonestyLabel";
        _verticalHonestyLabel.Dock = DockStyle.Fill;
        _verticalHonestyLabel.AutoSize = true;
        _verticalHonestyLabel.Margin = new Padding(0, 4, 0, 0);
        _verticalHonestyLabel.Visible = false;

        previewStack.Controls.Add(_previewSurface, 0, 0);
        previewStack.Controls.Add(_layoutHonestyLabel, 0, 1);
        previewStack.Controls.Add(_verticalHonestyLabel, 0, 2);

        layout.Controls.Add(header, 0, 0);
        layout.Controls.Add(previewStack, 0, 1);
        card.Controls.Add(layout);
        return card;
    }

    private void OnVerticalToggleChanged(object? sender, EventArgs e)
    {
        var on = _verticalToggle.Checked;
        _previewSurface.SetShowVertical(on);
        _verticalHonestyLabel.Visible = on;
        if (on)
        {
            _verticalHonestyLabel.Text =
                VerticalCanvas.DualDestinationHonesty + " " + VerticalCanvas.RecordingHonesty;
            if (DualOutput.IsEnabled(_alsoSendToBox.SelectedItem?.ToString()))
            {
                _verticalHonestyLabel.Text += " " + DualOutput.ReceiverProofHonesty;
            }
        }
        else
        {
            _verticalHonestyLabel.Text = string.Empty;
        }
    }

    private void OnLayoutSelectionChanged(object? sender, EventArgs e)
    {
        if (_suppressLayoutUi || _layoutBox.SelectedItem is not NamedLayoutCatalog.Entry entry)
        {
            return;
        }

        _streamService.Layouts.Apply(entry.Kind);
        _layoutHonestyLabel.Text = _streamService.Layouts.HonestyNote;
    }

    private Control BuildWorkspace()
    {
        var workspace = new TableLayoutPanel
        {
            Name = "mainWorkspace",
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 1,
            Margin = new Padding(0, 0, 0, 14),
            Tag = "background"
        };
        // Preview stays dominant in the row above; layers stay a short list here.
        workspace.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 46F));
        workspace.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 28F));
        workspace.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 26F));
        workspace.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        var settings = BuildSettingsCard();
        settings.Margin = new Padding(0, 0, 6, 0);
        var layers = BuildLayersCard();
        layers.Margin = new Padding(6, 0, 6, 0);
        var session = BuildSessionCard();
        session.Margin = new Padding(6, 0, 0, 0);

        workspace.Controls.Add(settings, 0, 0);
        workspace.Controls.Add(layers, 1, 0);
        workspace.Controls.Add(session, 2, 0);
        return workspace;
    }

    private Control BuildLayersCard()
    {
        var card = CreateCardPanel();
        card.Name = "layersCard";
        card.AutoScroll = true;
        _layerInspector = new LayerInspectorPanel(_streamService.Layers, _streamService.Cameras)
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0)
        };
        card.Controls.Add(_layerInspector);
        return card;
    }

    private Control BuildSettingsCard()
    {
        var card = CreateCardPanel();
        // Lower AutoSize rows (Pick, Privacy off, mic/loopback) overflow on short
        // workspace heights; allow in-card scroll instead of silent clipping.
        card.AutoScroll = true;
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 38,
            Tag = "surface"
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58F));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42F));
        for (var row = 0; row < 38; row++)
        {
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        }

        var title = CreateLabel("STREAM SETTINGS", "heading", 9F, bold: true);
        title.Margin = new Padding(0, 0, 0, 7);
        layout.Controls.Add(title, 0, 0);
        layout.SetColumnSpan(title, 2);

        _destinationLabel = CreateLabel("WHERE TO SEND / RECORD", "muted", 8F, bold: true);
        _destinationLabel.Name = "destinationLabel";
        _destinationLabel.Margin = new Padding(0, 2, 0, 3);
        layout.Controls.Add(_destinationLabel, 0, 1);
        layout.SetColumnSpan(_destinationLabel, 2);

        _destinationBox = new ComboBox
        {
            Name = "destinationComboBox",
            Dock = DockStyle.Fill,
            DropDownStyle = ComboBoxStyle.DropDownList,
            FlatStyle = FlatStyle.Flat,
            Margin = new Padding(0, 0, 0, 3),
            Tag = "input",
            TabIndex = 0,
            AccessibleName = "Destination",
            AccessibleDescription = "Choose a platform or Record to this PC first. Protocol names stay secondary."
        };
        _destinationBox.Items.AddRange(OutputDestination.All.Cast<object>().ToArray());
        _destinationBox.SelectedItem = OutputDestination.LocalTest;
        _destinationBox.SelectedIndexChanged += (_, _) => OnDestinationChanged();
        layout.Controls.Add(_destinationBox, 0, 2);
        layout.SetColumnSpan(_destinationBox, 2);

        _destinationHonestyLabel = CreateLabel(OutputDestination.NonRtmpReceiverHonesty, "muted", 8F, bold: false);
        _destinationHonestyLabel.Name = "destinationHonestyLabel";
        _destinationHonestyLabel.Margin = new Padding(0, 0, 0, 5);
        _destinationHonestyLabel.MaximumSize = new Size(420, 0);
        _destinationHonestyLabel.AutoSize = true;
        layout.Controls.Add(_destinationHonestyLabel, 0, 3);
        layout.SetColumnSpan(_destinationHonestyLabel, 2);

        _urlLabel = CreateLabel("SERVER URL (SECONDARY)", "muted", 8F, bold: true);
        _urlLabel.Name = "serverUrlLabel";
        _urlLabel.Margin = new Padding(0, 2, 0, 3);
        layout.Controls.Add(_urlLabel, 0, 4);
        layout.SetColumnSpan(_urlLabel, 2);

        _urlBox = new TextBox
        {
            Name = "serverUrlTextBox",
            Text = "rtmp://localhost/live",
            Dock = DockStyle.Fill,
            Height = 30,
            BorderStyle = BorderStyle.FixedSingle,
            Margin = new Padding(0, 0, 0, 5),
            Tag = "input",
            TabIndex = 1,
            AccessibleName = "Server URL",
            AccessibleDescription = "Protocol URL for the chosen destination. Stream keys stay ephemeral and are not persisted."
        };
        layout.Controls.Add(_urlBox, 0, 5);
        layout.SetColumnSpan(_urlBox, 2);

        var keyLabel = CreateLabel("STREAM KEY (NOT SAVED)", "muted", 8F, bold: true);
        keyLabel.Margin = new Padding(0, 2, 0, 3);
        layout.Controls.Add(keyLabel, 0, 6);
        layout.SetColumnSpan(keyLabel, 2);

        _keyBox = new TextBox
        {
            Name = "streamKeyTextBox",
            UseSystemPasswordChar = true,
            Dock = DockStyle.Fill,
            Height = 30,
            BorderStyle = BorderStyle.FixedSingle,
            Margin = new Padding(0, 0, 0, 5),
            Tag = "input",
            TabIndex = 2,
            AccessibleName = "Stream key, masked",
            AccessibleDescription = "The stream key remains masked, is never persisted, and is never shown in status text."
        };
        layout.Controls.Add(_keyBox, 0, 7);
        layout.SetColumnSpan(_keyBox, 2);

        _alsoSendToLabel = CreateLabel("ALSO SEND TO", "muted", 8F, bold: true);
        _alsoSendToLabel.Name = "alsoSendToLabel";
        _alsoSendToLabel.Margin = new Padding(0, 8, 0, 3);
        layout.Controls.Add(_alsoSendToLabel, 0, 8);
        layout.SetColumnSpan(_alsoSendToLabel, 2);

        _alsoSendToBox = new ComboBox
        {
            Name = "alsoSendToComboBox",
            Dock = DockStyle.Fill,
            DropDownStyle = ComboBoxStyle.DropDownList,
            FlatStyle = FlatStyle.Flat,
            Margin = new Padding(0, 0, 0, 3),
            Tag = "input",
            AccessibleName = DualOutput.AlsoSendToLabel,
            AccessibleDescription =
                "Optional second destination. Landscape stays on the primary destination; vertical goes here."
        };
        _alsoSendToBox.Items.AddRange(DualOutput.AlsoSendToChoices.Cast<object>().ToArray());
        _alsoSendToBox.SelectedItem = DualOutput.Off;
        _alsoSendToBox.SelectedIndexChanged += (_, _) => OnAlsoSendToChanged();
        layout.Controls.Add(_alsoSendToBox, 0, 9);
        layout.SetColumnSpan(_alsoSendToBox, 2);

        _alsoHonestyLabel = CreateLabel(DualOutput.ReceiverProofHonesty, "muted", 8F, bold: false);
        _alsoHonestyLabel.Name = "alsoSendToHonestyLabel";
        _alsoHonestyLabel.Margin = new Padding(0, 0, 0, 5);
        _alsoHonestyLabel.MaximumSize = new Size(420, 0);
        _alsoHonestyLabel.AutoSize = true;
        _alsoHonestyLabel.Visible = false;
        layout.Controls.Add(_alsoHonestyLabel, 0, 10);
        layout.SetColumnSpan(_alsoHonestyLabel, 2);

        _alsoUrlLabel = CreateLabel("ALSO SERVER URL", "muted", 8F, bold: true);
        _alsoUrlLabel.Name = "alsoServerUrlLabel";
        _alsoUrlLabel.Margin = new Padding(0, 2, 0, 3);
        _alsoUrlLabel.Visible = false;
        layout.Controls.Add(_alsoUrlLabel, 0, 11);
        layout.SetColumnSpan(_alsoUrlLabel, 2);

        _alsoUrlBox = new TextBox
        {
            Name = "alsoServerUrlTextBox",
            Dock = DockStyle.Fill,
            Height = 30,
            BorderStyle = BorderStyle.FixedSingle,
            Margin = new Padding(0, 0, 0, 5),
            Tag = "input",
            AccessibleName = "Also send to server URL",
            AccessibleDescription = "Protocol URL for the Also send to destination. Stream keys stay ephemeral."
        };
        layout.Controls.Add(_alsoUrlBox, 0, 12);
        layout.SetColumnSpan(_alsoUrlBox, 2);

        _alsoKeyLabel = CreateLabel("ALSO STREAM KEY (NOT SAVED)", "muted", 8F, bold: true);
        _alsoKeyLabel.Name = "alsoStreamKeyLabel";
        _alsoKeyLabel.Margin = new Padding(0, 2, 0, 3);
        _alsoKeyLabel.Visible = false;
        layout.Controls.Add(_alsoKeyLabel, 0, 13);
        layout.SetColumnSpan(_alsoKeyLabel, 2);

        _alsoKeyBox = new TextBox
        {
            Name = "alsoStreamKeyTextBox",
            UseSystemPasswordChar = true,
            Dock = DockStyle.Fill,
            Height = 30,
            BorderStyle = BorderStyle.FixedSingle,
            Margin = new Padding(0, 0, 0, 5),
            Tag = "input",
            AccessibleName = "Also send to stream key, masked",
            AccessibleDescription = "Also-send-to stream key remains masked and is never persisted."
        };
        layout.Controls.Add(_alsoKeyBox, 0, 14);
        layout.SetColumnSpan(_alsoKeyBox, 2);

        _primaryLaneStatusLabel = CreateLabel("Primary (Landscape): Stopped", "muted", 8F, bold: false);
        _primaryLaneStatusLabel.Name = "primaryLaneStatusLabel";
        _primaryLaneStatusLabel.Margin = new Padding(0, 2, 0, 2);
        layout.Controls.Add(_primaryLaneStatusLabel, 0, 15);
        layout.SetColumnSpan(_primaryLaneStatusLabel, 2);

        _alsoLaneStatusLabel = CreateLabel("Also send to (Vertical): Off", "muted", 8F, bold: false);
        _alsoLaneStatusLabel.Name = "alsoLaneStatusLabel";
        _alsoLaneStatusLabel.Margin = new Padding(0, 0, 0, 5);
        _alsoLaneStatusLabel.Visible = false;
        layout.Controls.Add(_alsoLaneStatusLabel, 0, 16);
        layout.SetColumnSpan(_alsoLaneStatusLabel, 2);

        var encoderLabel = CreateLabel("ENCODER", "muted", 8F, bold: true);
        encoderLabel.Margin = new Padding(0, 2, 8, 3);
        var bitrateLabel = CreateLabel("BITRATE (KBPS)", "muted", 8F, bold: true);
        bitrateLabel.Margin = new Padding(0, 2, 0, 3);
        layout.Controls.Add(encoderLabel, 0, 17);
        layout.Controls.Add(bitrateLabel, 1, 17);

        _encoderBox = new ComboBox
        {
            Name = "encoderComboBox",
            Dock = DockStyle.Fill,
            DropDownStyle = ComboBoxStyle.DropDownList,
            FlatStyle = FlatStyle.Flat,
            Margin = new Padding(0, 0, 8, 0),
            Tag = "input",
            TabIndex = 3,
            AccessibleName = "Encoder",
            AccessibleDescription = "Select Auto, NVENC, QSV, AMF, or x264. Auto probes FFmpeg and never invents unsupported hardware."
        };
        // Full catalog until Shown probes FFmpeg and applies AdvertisedLabels.
        _encoderBox.Items.AddRange(new object[] { "Auto", "NVENC", "QSV", "AMF", "x264" });
        _encoderBox.SelectedIndex = Array.IndexOf(EncoderLabels.AllSelectable, EncoderLabels.X264);

        _bitrateBox = new NumericUpDown
        {
            Name = "bitrateNumericUpDown",
            Dock = DockStyle.Fill,
            Minimum = StreamConfigValidator.MinBitrateKbps,
            Maximum = StreamConfigValidator.MaxBitrateKbps,
            Value = 6000,
            ThousandsSeparator = true,
            TextAlign = HorizontalAlignment.Right,
            Margin = new Padding(0),
            Tag = "input",
            TabIndex = 4,
            AccessibleName = "Bitrate in kilobits per second",
            AccessibleDescription = "Choose a bitrate from 500 through 50,000 kilobits per second."
        };
        layout.Controls.Add(_encoderBox, 0, 18);
        layout.Controls.Add(_bitrateBox, 1, 18);

        var inputLabel = CreateLabel("INPUT", "muted", 8F, bold: true);
        inputLabel.Margin = new Padding(0, 8, 0, 3);
        layout.Controls.Add(inputLabel, 0, 19);
        layout.SetColumnSpan(inputLabel, 2);

        _inputKindBox = new ComboBox
        {
            Name = "inputKindComboBox",
            Dock = DockStyle.Fill,
            DropDownStyle = ComboBoxStyle.DropDownList,
            FlatStyle = FlatStyle.Flat,
            Margin = new Padding(0, 0, 0, 5),
            Tag = "input",
            AccessibleName = "Input kind",
            AccessibleDescription = "Synthetic lavfi test pattern or Windows Graphics Capture with WASAPI audio."
        };
        _inputKindBox.Items.AddRange(new object[] { "Synthetic (lavfi)", "Windows Capture (WGC)" });
        _inputKindBox.SelectedIndex = 0;
        _inputKindBox.SelectedIndexChanged += (_, _) => RefreshValidation();
        layout.Controls.Add(_inputKindBox, 0, 20);
        layout.SetColumnSpan(_inputKindBox, 2);

        _captureSourceLabel = CreateLabel("Capture source: (none)", "muted", 8F, bold: false);
        _captureSourceLabel.Margin = new Padding(0, 2, 0, 3);
        layout.Controls.Add(_captureSourceLabel, 0, 21);
        layout.SetColumnSpan(_captureSourceLabel, 2);

        _pickSourceButton = new Button
        {
            Text = "Pick display / window",
            Name = "pickCaptureSourceButton",
            Tag = "secondary",
            AutoSize = true,
            MinimumSize = new Size(160, 32),
            Margin = new Padding(0, 0, 8, 5),
            AccessibleName = "Pick capture source",
            AccessibleDescription = "Opens the Windows Graphics Capture picker. Cancel and deny are handled explicitly."
        };
        _pickSourceButton.Click += async (_, _) => await PickCaptureSourceAsync();
        layout.Controls.Add(_pickSourceButton, 0, 22);

        _privacyOffButton = new Button
        {
            Text = "Privacy off",
            Name = "privacyOffButton",
            Tag = "secondary",
            AutoSize = true,
            MinimumSize = new Size(120, 32),
            Margin = new Padding(0, 0, 0, 5),
            AccessibleName = "Privacy off",
            AccessibleDescription = "Immediately stops admitting capture samples and flushes bounded queues."
        };
        _privacyOffButton.Click += (_, _) =>
        {
            _streamService.PrivacyOff();
            _activityLabel.Text = "Privacy off — capture queues flushed; preview cleared."
                + (string.IsNullOrWhiteSpace(_streamService.LastCaptureBridgeSummary)
                    ? string.Empty
                    : " " + _streamService.LastCaptureBridgeSummary);
        };
        layout.Controls.Add(_privacyOffButton, 1, 22);

        var micLabel = CreateLabel("MICROPHONE", "muted", 8F, bold: true);
        micLabel.Margin = new Padding(0, 2, 8, 3);
        var loopLabel = CreateLabel("DESKTOP AUDIO", "muted", 8F, bold: true);
        loopLabel.Margin = new Padding(0, 2, 0, 3);
        layout.Controls.Add(micLabel, 0, 23);
        layout.Controls.Add(loopLabel, 1, 23);

        _micBox = new ComboBox
        {
            Name = "microphoneComboBox",
            Dock = DockStyle.Fill,
            DropDownStyle = ComboBoxStyle.DropDownList,
            FlatStyle = FlatStyle.Flat,
            Margin = new Padding(0, 0, 8, 0),
            Tag = "input",
            AccessibleName = "Microphone"
        };
        _loopbackBox = new ComboBox
        {
            Name = "loopbackComboBox",
            Dock = DockStyle.Fill,
            DropDownStyle = ComboBoxStyle.DropDownList,
            FlatStyle = FlatStyle.Flat,
            Margin = new Padding(0),
            Tag = "input",
            AccessibleName = "Desktop audio loopback"
        };
        PopulateAudioEndpoints();
        layout.Controls.Add(_micBox, 0, 24);
        layout.Controls.Add(_loopbackBox, 1, 24);

        _audioMixerStrip = new AudioMixerStripPanel(_streamService.Mixer)
        {
            Dock = DockStyle.Top,
            Margin = new Padding(0, 4, 0, 4)
        };
        layout.Controls.Add(_audioMixerStrip, 0, 25);
        layout.SetColumnSpan(_audioMixerStrip, 2);

        var cameraLabel = CreateLabel("CAMERA", "muted", 8F, bold: true);
        cameraLabel.Margin = new Padding(0, 8, 8, 3);
        var modeLabel = CreateLabel("CAMERA MODE", "muted", 8F, bold: true);
        modeLabel.Margin = new Padding(0, 8, 0, 3);
        layout.Controls.Add(cameraLabel, 0, 26);
        layout.Controls.Add(modeLabel, 1, 26);

        _cameraBox = new ComboBox
        {
            Name = "cameraDeviceComboBox",
            Dock = DockStyle.Fill,
            DropDownStyle = ComboBoxStyle.DropDownList,
            FlatStyle = FlatStyle.Flat,
            Margin = new Padding(0, 0, 8, 0),
            Tag = "input",
            AccessibleName = "Camera",
            AccessibleDescription = "Pick a UVC webcam, capture card, or virtual camera by plain name."
        };
        _cameraModeBox = new ComboBox
        {
            Name = "cameraModeComboBox",
            Dock = DockStyle.Fill,
            DropDownStyle = ComboBoxStyle.DropDownList,
            FlatStyle = FlatStyle.Flat,
            Margin = new Padding(0),
            Tag = "input",
            AccessibleName = "Camera mode",
            AccessibleDescription = "Modes the connected device reports, such as 4K · 30 fps."
        };
        _cameraHonestyLabel = CreateLabel(
            _streamService.Cameras.BackendDescription + " " + CameraDeviceInfo.VendorNonUvcHonesty,
            "muted",
            8F,
            bold: false);
        _cameraHonestyLabel.Name = "cameraHonestyLabel";
        _cameraHonestyLabel.Margin = new Padding(0, 4, 0, 0);

        _cameraBox.SelectedIndexChanged += OnCameraDeviceChanged;
        _cameraModeBox.SelectedIndexChanged += OnCameraModeChanged;
        PopulateCameraDevices();
        _streamService.Cameras.Changed += () =>
        {
            if (IsHandleCreated && InvokeRequired)
            {
                BeginInvoke(PopulateCameraDevices);
            }
            else
            {
                PopulateCameraDevices();
            }
        };
        layout.Controls.Add(_cameraBox, 0, 27);
        layout.Controls.Add(_cameraModeBox, 1, 27);
        layout.Controls.Add(_cameraHonestyLabel, 0, 28);
        layout.SetColumnSpan(_cameraHonestyLabel, 2);

        _useMyPhoneButton = new Button
        {
            Text = "Use my phone",
            Name = "useMyPhoneButton",
            Tag = "secondary",
            AutoSize = true,
            MinimumSize = new Size(140, 32),
            Margin = new Padding(0, 8, 8, 4),
            AccessibleName = "Use my phone",
            AccessibleDescription =
                "Select a plugged-in or Windows-connected phone, or show a QR code for the no-install browser page."
        };
        _useMyPhoneButton.Click += (_, _) => OnUseMyPhoneClicked();
        layout.Controls.Add(_useMyPhoneButton, 0, 29);

        _phonePairingLabel = CreateLabel(
            SourceCatalog.PhoneWaitingHonesty,
            "muted",
            8F,
            bold: false);
        _phonePairingLabel.Name = "phonePairingLabel";
        _phonePairingLabel.Margin = new Padding(0, 10, 0, 0);
        layout.Controls.Add(_phonePairingLabel, 1, 29);

        _pulseCastRemoteButton = new Button
        {
            Text = "PulseCast Remote",
            Name = "pulseCastRemoteButton",
            Tag = "secondary",
            AutoSize = true,
            MinimumSize = new Size(140, 32),
            Margin = new Padding(0, 8, 8, 4),
            AccessibleName = "PulseCast Remote",
            AccessibleDescription =
                "Show a QR code so a phone on the same Wi-Fi can control layouts, mute, and Go live."
        };
        _pulseCastRemoteButton.Click += (_, _) => OnPulseCastRemoteClicked();
        layout.Controls.Add(_pulseCastRemoteButton, 0, 30);

        _remotePairingLabel = CreateLabel(
            PulseCastRemote.CombinedHonesty,
            "muted",
            8F,
            bold: false);
        _remotePairingLabel.Name = "remotePairingLabel";
        _remotePairingLabel.Margin = new Padding(0, 10, 0, 0);
        layout.Controls.Add(_remotePairingLabel, 1, 30);

        var recordPathLabel = CreateLabel("SAVE A COPY PATH", "muted", 8F, bold: true);
        recordPathLabel.Margin = new Padding(0, 8, 0, 3);
        layout.Controls.Add(recordPathLabel, 0, 31);
        layout.SetColumnSpan(recordPathLabel, 2);

        _recordPathBox = new TextBox
        {
            Name = "localRecordingPathTextBox",
            Dock = DockStyle.Fill,
            Height = 30,
            BorderStyle = BorderStyle.FixedSingle,
            Margin = new Padding(0, 0, 0, 5),
            Tag = "input",
            Text = LocalRecordingPaths.DefaultRecordingPath(),
            AccessibleName = "Local recording path",
            AccessibleDescription = "MP4 path used when Save a copy is on or destination is Record to this PC."
        };
        layout.Controls.Add(_recordPathBox, 0, 32);
        layout.SetColumnSpan(_recordPathBox, 2);

        var wgcStatus = CreateLabel(WgcCapability.Describe(), "muted", 8F, bold: false);
        wgcStatus.Margin = new Padding(0, 6, 0, 0);
        layout.Controls.Add(wgcStatus, 0, 33);
        layout.SetColumnSpan(wgcStatus, 2);

        _settingsAdvancedToggle = new CheckBox
        {
            Name = "settingsAdvancedCheckBox",
            Text = "Advanced",
            AutoSize = true,
            Margin = new Padding(0, 10, 0, 4),
            Tag = "muted",
            AccessibleName = "Advanced settings",
            AccessibleDescription =
                "Replay buffer, virtual camera, optional studio mode, and hotkeys. Off and hidden until opened."
        };
        _settingsAdvancedToggle.CheckedChanged += (_, _) =>
        {
            _settingsAdvancedPanel.Visible = _settingsAdvancedToggle.Checked;
        };
        layout.Controls.Add(_settingsAdvancedToggle, 0, 34);
        layout.SetColumnSpan(_settingsAdvancedToggle, 2);

        _settingsAdvancedPanel = BuildSettingsAdvancedPanel();
        _settingsAdvancedPanel.Visible = false;
        layout.Controls.Add(_settingsAdvancedPanel, 0, 35);
        layout.SetColumnSpan(_settingsAdvancedPanel, 2);

        _replayStudioHonestyLabel = CreateLabel(
            ReplayBuffer.SoakHonesty + " " + VirtualCameraOutput.OsDriverHonesty + " "
            + VirtualCameraOutput.SoakHonesty + " " + StudioMode.DefaultWindowHonesty,
            "muted",
            8F,
            bold: false);
        _replayStudioHonestyLabel.Name = "replayStudioHonestyLabel";
        _replayStudioHonestyLabel.Margin = new Padding(0, 4, 0, 0);
        _replayStudioHonestyLabel.MaximumSize = new Size(420, 0);
        _replayStudioHonestyLabel.AutoSize = true;
        layout.Controls.Add(_replayStudioHonestyLabel, 0, 36);
        layout.SetColumnSpan(_replayStudioHonestyLabel, 2);

        card.Controls.Add(layout);
        return card;
    }

    private Panel BuildSettingsAdvancedPanel()
    {
        var panel = new Panel
        {
            Name = "settingsAdvancedPanel",
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Margin = new Padding(0, 0, 0, 4),
            Tag = "surface"
        };

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 8,
            Tag = "surface"
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58F));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42F));
        for (var row = 0; row < 8; row++)
        {
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        }

        _replayBufferToggle = new CheckBox
        {
            Name = "replayBufferCheckBox",
            Text = "Replay buffer",
            AutoSize = true,
            Margin = new Padding(0, 2, 8, 3),
            Tag = "surface",
            AccessibleName = "Replay buffer",
            AccessibleDescription = "Keep a short circular buffer to save a replay. Off until enabled."
        };
        _replayBufferToggle.CheckedChanged += (_, _) => ApplyReplayBufferUiState();

        _replaySecondsBox = new NumericUpDown
        {
            Name = "replayBufferSecondsNumericUpDown",
            Dock = DockStyle.Fill,
            Minimum = ReplayBuffer.MinSeconds,
            Maximum = ReplayBuffer.MaxSeconds,
            Value = ReplayBuffer.DefaultSeconds,
            Margin = new Padding(0, 0, 0, 3),
            Tag = "input",
            AccessibleName = "Replay length in seconds"
        };
        layout.Controls.Add(_replayBufferToggle, 0, 0);
        layout.Controls.Add(_replaySecondsBox, 1, 0);

        _virtualCameraToggle = new CheckBox
        {
            Name = "virtualCameraCheckBox",
            Text = "Virtual camera",
            AutoSize = true,
            Margin = new Padding(0, 4, 0, 3),
            Tag = "surface",
            AccessibleName = "Virtual camera",
            AccessibleDescription = "Offer PulseCast as a virtual camera for other apps. Off until enabled."
        };
        layout.Controls.Add(_virtualCameraToggle, 0, 1);
        layout.SetColumnSpan(_virtualCameraToggle, 2);

        _studioModeToggle = new CheckBox
        {
            Name = "studioModeToggle",
            Text = "Studio mode",
            AutoSize = true,
            Margin = new Padding(0, 4, 8, 3),
            Tag = "surface",
            AccessibleName = "Studio mode",
            AccessibleDescription =
                "Optional second look before it goes out. Not the default window — off until enabled."
        };
        _studioModeToggle.CheckedChanged += (_, _) => ApplyStudioModeUiState();

        _studioTransitionBox = new ComboBox
        {
            Name = "studioTransitionComboBox",
            Dock = DockStyle.Fill,
            DropDownStyle = ComboBoxStyle.DropDownList,
            FlatStyle = FlatStyle.Flat,
            Margin = new Padding(0, 0, 0, 3),
            Tag = "input",
            AccessibleName = "Studio transition",
            AccessibleDescription = "Cut or Fade when taking preview to program."
        };
        _studioTransitionBox.Items.AddRange(new object[] { "Cut", "Fade" });
        _studioTransitionBox.SelectedIndex = 0;
        layout.Controls.Add(_studioModeToggle, 0, 2);
        layout.Controls.Add(_studioTransitionBox, 1, 2);

        var hotkeyLabel = CreateLabel("HOTKEYS", "muted", 8F, bold: true);
        hotkeyLabel.Margin = new Padding(0, 8, 0, 3);
        layout.Controls.Add(hotkeyLabel, 0, 3);
        layout.SetColumnSpan(hotkeyLabel, 2);

        _hotkeyGoLiveBox = CreateHotkeyBox("hotkeyGoLiveTextBox", "Go live hotkey", "F9");
        _hotkeyStopBox = CreateHotkeyBox("hotkeyStopTextBox", "Stop hotkey", "F10");
        _hotkeyMuteBox = CreateHotkeyBox("hotkeyMuteTextBox", "Mute hotkey", "F8");
        _hotkeyLayoutBox = CreateHotkeyBox("hotkeyLayoutSwitchTextBox", "Layout switch hotkey", "F7");

        var goLiveLabel = CreateLabel("Go live", "muted", 8F, bold: false);
        var stopLabel = CreateLabel("Stop", "muted", 8F, bold: false);
        layout.Controls.Add(goLiveLabel, 0, 4);
        layout.Controls.Add(_hotkeyGoLiveBox, 1, 4);
        layout.Controls.Add(stopLabel, 0, 5);
        layout.Controls.Add(_hotkeyStopBox, 1, 5);

        var muteLabel = CreateLabel("Mute", "muted", 8F, bold: false);
        var layoutHotkeyLabel = CreateLabel("Layout switch", "muted", 8F, bold: false);
        layout.Controls.Add(muteLabel, 0, 6);
        layout.Controls.Add(_hotkeyMuteBox, 1, 6);
        layout.Controls.Add(layoutHotkeyLabel, 0, 7);
        layout.Controls.Add(_hotkeyLayoutBox, 1, 7);

        ApplyReplayBufferUiState();
        ApplyStudioModeUiState();
        panel.Controls.Add(layout);
        return panel;
    }

    private static TextBox CreateHotkeyBox(string name, string accessibleName, string defaultValue) => new()
    {
        Name = name,
        Text = defaultValue,
        Dock = DockStyle.Fill,
        Height = 28,
        BorderStyle = BorderStyle.FixedSingle,
        Margin = new Padding(0, 0, 0, 3),
        Tag = "input",
        AccessibleName = accessibleName,
        AccessibleDescription = "Configured in Advanced. Examples: F9, Ctrl+M."
    };

    private void ApplyReplayBufferUiState()
    {
        if (_replaySecondsBox is null)
        {
            return;
        }

        _replaySecondsBox.Enabled = _replayBufferToggle.Checked;
    }

    private void ApplyStudioModeUiState()
    {
        if (_studioTransitionBox is null)
        {
            return;
        }

        _studioTransitionBox.Enabled = _studioModeToggle.Checked;
        if (_studioModeToggle.Checked)
        {
            _streamService.Studio.Enable();
            _streamService.Studio.Transition = StudioMode.ParseTransition(_studioTransitionBox.SelectedItem?.ToString());
        }
        else
        {
            _streamService.Studio.Disable();
        }
    }

    private void PopulateCameraDevices()
    {
        _suppressCameraUi = true;
        try
        {
            var previousId = (_cameraBox.SelectedItem as CameraDeviceItem)?.Id;
            _cameraBox.Items.Clear();
            _cameraBox.Items.Add(new CameraDeviceItem(null, "(none — plug in a UVC device)"));
            foreach (var device in _streamService.Cameras.Devices)
            {
                var suffix = device.Kind switch
                {
                    CameraDeviceKind.Phone => " · phone",
                    CameraDeviceKind.CaptureCard => " · capture card",
                    CameraDeviceKind.VirtualCamera => " · virtual",
                    _ => string.Empty
                };
                _cameraBox.Items.Add(new CameraDeviceItem(device.Id, device.PlainName + suffix));
            }

            var select = 0;
            if (!string.IsNullOrEmpty(previousId))
            {
                for (var i = 0; i < _cameraBox.Items.Count; i++)
                {
                    if (_cameraBox.Items[i] is CameraDeviceItem item
                        && string.Equals(item.Id, previousId, StringComparison.Ordinal))
                    {
                        select = i;
                        break;
                    }
                }
            }
            else if (_cameraBox.Items.Count > 1)
            {
                select = 1;
            }

            _cameraBox.SelectedIndex = select;
            PopulateCameraModes();
            RefreshCameraHonesty();
        }
        finally
        {
            _suppressCameraUi = false;
        }
    }

    private void PopulateCameraModes()
    {
        _cameraModeBox.Items.Clear();
        var device = SelectedCameraDevice();
        if (device is null || device.Modes.Count == 0)
        {
            _cameraModeBox.Items.Add(new CameraModeItem(null, "(no modes reported yet)"));
            _cameraModeBox.SelectedIndex = 0;
            return;
        }

        foreach (var mode in device.Modes)
        {
            _cameraModeBox.Items.Add(new CameraModeItem(mode, mode.DisplayLabel));
        }

        var auto = CameraCaptureMode.AutoPick(device.Modes);
        var index = 0;
        for (var i = 0; i < _cameraModeBox.Items.Count; i++)
        {
            if (_cameraModeBox.Items[i] is CameraModeItem item
                && item.Mode is not null
                && item.Mode.Width == auto.Width
                && item.Mode.Height == auto.Height
                && item.Mode.FramesPerSecond == auto.FramesPerSecond)
            {
                index = i;
                break;
            }
        }

        _cameraModeBox.SelectedIndex = index;
    }

    private void OnCameraDeviceChanged(object? sender, EventArgs e)
    {
        if (_suppressCameraUi)
        {
            return;
        }

        PopulateCameraModes();
        ApplySelectedCameraToLayers();
        RefreshCameraHonesty();
    }

    private void OnCameraModeChanged(object? sender, EventArgs e)
    {
        if (_suppressCameraUi)
        {
            return;
        }

        ApplySelectedCameraToLayers();
        RefreshCameraHonesty();
    }

    private CameraDeviceInfo? SelectedCameraDevice()
    {
        if (_cameraBox.SelectedItem is not CameraDeviceItem item || string.IsNullOrEmpty(item.Id))
        {
            return null;
        }

        return _streamService.Cameras.FindById(item.Id);
    }

    private void ApplySelectedCameraToLayers()
    {
        var device = SelectedCameraDevice();
        var modeItem = _cameraModeBox.SelectedItem as CameraModeItem;
        _streamService.Layouts.PreferredWebcamId =
            device?.Kind == CameraDeviceKind.Webcam ? device.Id : null;

        foreach (var layer in _streamService.Layers.Layers)
        {
            if (CameraLayerBinder.KindForLayer(layer.Kind) is not { } kind)
            {
                continue;
            }

            if (device is null)
            {
                continue;
            }

            if (device.Kind != kind)
            {
                continue;
            }

            if (modeItem?.Mode is not null)
            {
                CameraLayerBinder.Bind(layer, device, modeItem.Mode);
            }
            else
            {
                CameraLayerBinder.TryBindFromHub(layer, _streamService.Cameras, kind);
            }
        }

        if (_streamService.Layouts.Current is NamedLayoutKind.ScreenAndCamera or NamedLayoutKind.Camera)
        {
            _streamService.Layouts.Apply(_streamService.Layouts.Current);
            // Re-apply preferred mode after layout bind (layout AutoPicks).
            if (device?.Kind == CameraDeviceKind.Webcam && modeItem?.Mode is not null)
            {
                foreach (var layer in _streamService.Layers.Layers.Where(l => l.Kind == PreviewLayerKind.CameraStub))
                {
                    CameraLayerBinder.Bind(layer, device, modeItem.Mode);
                }

                _streamService.Layers.NotifyMutated();
            }

            _layoutHonestyLabel.Text = _streamService.Layouts.HonestyNote;
        }

        _streamService.Layers.NotifyMutated();
    }

    private void RefreshCameraHonesty()
    {
        if (_cameraHonestyLabel is null)
        {
            return;
        }

        var device = SelectedCameraDevice();
        if (device is null)
        {
            _cameraHonestyLabel.Text =
                _streamService.Cameras.BackendDescription
                + " Plug in a UVC webcam or capture card — it appears by plain name. "
                + CameraDeviceInfo.VendorNonUvcHonesty;
            return;
        }

        var mode = (_cameraModeBox.SelectedItem as CameraModeItem)?.Mode;
        var modeText = mode?.DisplayLabel ?? "modes appear when the device reports them";
        var vendor = device.IsUvcClassCompliant
            ? string.Empty
            : " " + (string.IsNullOrWhiteSpace(device.VendorHonestyNote)
                ? CameraDeviceInfo.VendorNonUvcHonesty
                : device.VendorHonestyNote);
        _cameraHonestyLabel.Text = $"{device.PlainName} — {modeText}.{vendor}";
    }

    private void OnUseMyPhoneClicked()
    {
        var host = TryGetLanIPv4() ?? "127.0.0.1";
        var pairing = PhonePairingSession.Start(host, port: 8787);
        var result = PhoneUseMyPhoneFlow.Resolve(_streamService.Cameras, pairing);

        if (result.Outcome == PhoneUseMyPhoneOutcome.SelectedExistingDevice && result.Device is not null)
        {
            _phonePairing = null;
            SelectCameraDevice(result.Device.Id);
            EnsurePhoneLayerBound(result.Device);
            _phonePairingLabel.Text =
                $"{result.Device.PlainName} selected — USB webcam or Windows connected camera. "
                + "PulseCast Remote can still pair on the same Wi-Fi.";
            _activityLabel.Text = $"Use my phone — {result.Device.PlainName}.";
            return;
        }

        _phonePairing = result.Pairing ?? pairing;
        EnsureLanRouter(_phonePairing);
        _phonePairingLabel.Text =
            $"Code {_phonePairing.PairingCode} — scan QR / open {_phonePairing.PairingUrl}. "
            + "For Windows connected camera first-time pairing, open Mobile devices in Windows Settings "
            + $"({PhonePairingSession.WindowsMobileDevicesSettingsUri}). "
            + _phonePairing.IngestHonestyNote;
        _activityLabel.Text =
            "Use my phone — scan the QR code on the same Wi-Fi. Nothing to install on the phone.";
    }

    private void OnPulseCastRemoteClicked()
    {
        EnsureLocalControlSurface();
        var host = TryGetLanIPv4() ?? "127.0.0.1";
        _phonePairing ??= PhonePairingSession.Start(host, port: 8787);
        EnsureLanRouter(_phonePairing);
        _remotePairingLabel.Text =
            $"Code {_phonePairing.PairingCode} — scan QR / open {_phonePairing.RemoteUrl}. "
            + "Layouts, mute, and Go live from the phone. "
            + PulseCastRemote.CombinedHonesty;
        _activityLabel.Text =
            "PulseCast Remote — same Wi-Fi pairing as Use my phone. Local network only.";
    }

    private void EnsureLanRouter(PhonePairingSession pairing)
    {
        EnsureLocalControlSurface();
        if (_localControl is null)
        {
            return;
        }

        var layoutLabels = NamedLayoutCatalog.Entries.Select(e => e.DisplayName).ToArray();
        _lanRouter = new LocalLanControlRouter(
            pairing.PairingCode,
            _localControl,
            phonePageHtml: PhoneWebAppPage.RenderHtml(new PhoneWebAppPageModel(
                pairing.PairingCode,
                new[] { "720p", "1080p", "Best the phone reports" })),
            remotePageHtml: RemoteControlPage.RenderHtml(new RemoteControlPageModel(
                pairing.PairingCode,
                layoutLabels)));
    }

    /// <summary>Test hook for the LAN remote router built from the current pairing session.</summary>
    internal LocalLanControlRouter? LanRouterForTests => _lanRouter;

    /// <summary>Test hook to set a plain-words 1.6-style load warning for remote status.</summary>
    internal void SetLoadWarningForTests(string? plain) => _loadWarning.PlainText = plain;

    /// <summary>Test hook for the reusable local control surface.</summary>
    internal ILocalControlSurface? LocalControlForTests => _localControl;

    private void SelectCameraDevice(string deviceId)
    {
        for (var i = 0; i < _cameraBox.Items.Count; i++)
        {
            if (_cameraBox.Items[i] is CameraDeviceItem item
                && string.Equals(item.Id, deviceId, StringComparison.Ordinal))
            {
                _cameraBox.SelectedIndex = i;
                return;
            }
        }
    }

    private void EnsurePhoneLayerBound(CameraDeviceInfo device)
    {
        var layer = _streamService.Layers.Layers.FirstOrDefault(l => l.Kind == PreviewLayerKind.PhoneStub)
                    ?? _streamService.Layers.AddFromSource(SourceKind.YourPhone);
        if (device.Modes.Count > 0)
        {
            CameraLayerBinder.Bind(layer, device, CameraCaptureMode.AutoPick(device.Modes));
        }
        else
        {
            CameraLayerBinder.TryBindFromHub(layer, _streamService.Cameras, CameraDeviceKind.Phone);
        }

        _streamService.Layers.SetVisible(layer.Id, true);
        _streamService.Layers.Select(layer.Id);
        _streamService.Layers.NotifyMutated();
    }

    private static string? TryGetLanIPv4()
    {
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up
                    || nic.NetworkInterfaceType is NetworkInterfaceType.Loopback)
                {
                    continue;
                }

                foreach (var addr in nic.GetIPProperties().UnicastAddresses)
                {
                    if (addr.Address.AddressFamily == AddressFamily.InterNetwork
                        && !System.Net.IPAddress.IsLoopback(addr.Address))
                    {
                        return addr.Address.ToString();
                    }
                }
            }
        }
        catch
        {
            // Honesty: fall back to loopback for pairing URL in constrained environments.
        }

        return null;
    }

    private void PopulateAudioEndpoints()
    {
        _micBox.Items.Clear();
        _loopbackBox.Items.Clear();
        _micBox.Items.Add(new EndpointItem(WasapiEndpointEnumerator.DefaultMicrophoneId, "Default microphone"));
        _loopbackBox.Items.Add(new EndpointItem(WasapiEndpointEnumerator.DefaultLoopbackId, "Default desktop audio"));

        try
        {
            foreach (var mic in WasapiEndpointEnumerator.EnumerateMicrophones())
            {
                _micBox.Items.Add(new EndpointItem(mic.Id, mic.IsDefault ? $"{mic.Name} (default)" : mic.Name));
            }

            foreach (var loop in WasapiEndpointEnumerator.EnumerateLoopbackRenderDevices())
            {
                _loopbackBox.Items.Add(new EndpointItem(loop.Id, loop.IsDefault ? $"{loop.Name} (default)" : loop.Name));
            }
        }
        catch
        {
            // Enumeration failure leaves defaults only.
        }

        _micBox.SelectedIndex = 0;
        _loopbackBox.SelectedIndex = 0;
    }

    private async Task PickCaptureSourceAsync()
    {
        if (!WgcCapability.IsSupported())
        {
            _activityLabel.Text = WgcCapability.Describe();
            _selectedCaptureItem = null;
            _selectedCaptureName = null;
            _captureSourceLabel.Text = "Capture source: unsupported";
            RefreshValidation();
            return;
        }

        var (selection, item) = await WgcSourcePicker.PickItemAsync(Handle).ConfigureAwait(true);
        switch (selection.Outcome)
        {
            case CaptureSelectionOutcome.Selected when item is not null:
                _selectedCaptureItem = item;
                _selectedCaptureName = selection.DisplayName;
                _captureSourceLabel.Text = "Capture source: " + selection.DisplayName;
                _activityLabel.Text = selection.Detail ?? "Source selected.";
                break;
            case CaptureSelectionOutcome.Canceled:
                _activityLabel.Text = selection.Detail ?? "Picker canceled.";
                break;
            case CaptureSelectionOutcome.Denied:
                _selectedCaptureItem = null;
                _selectedCaptureName = null;
                _captureSourceLabel.Text = "Capture source: denied";
                _activityLabel.Text = selection.Detail ?? "Capture access denied.";
                break;
            default:
                _selectedCaptureItem = null;
                _selectedCaptureName = null;
                _captureSourceLabel.Text = "Capture source: unsupported";
                _activityLabel.Text = selection.Detail ?? WgcCapability.Describe();
                break;
        }

        RefreshValidation();
    }

    private sealed record CameraDeviceItem(string? Id, string Label)
    {
        public override string ToString() => Label;
    }

    private sealed record CameraModeItem(CameraCaptureMode? Mode, string Label)
    {
        public override string ToString() => Label;
    }

    private sealed record EndpointItem(string Id, string Label)
    {
        public override string ToString() => Label;
    }

    private Control BuildSessionCard()
    {
        var card = CreateCardPanel();
        card.Name = "sessionCard";
        // The workspace row is only ~24% of the window. Without scroll, Start/Stop
        // clip at 1100×760 and 880×640.
        card.AutoScroll = true;
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 5,
            Tag = "surface"
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        for (var row = 0; row < 5; row++)
        {
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        }

        var title = CreateLabel("SESSION", "heading", 9F, bold: true);
        title.Margin = new Padding(0, 0, 0, 5);
        layout.Controls.Add(title, 0, 0);

        _sessionBadge.Text = "SERVICE WIRED · KEY EPHEMERAL";
        _sessionBadge.Name = "sessionBadgeLabel";
        _sessionBadge.AutoSize = true;
        _sessionBadge.UseMnemonic = false;
        _sessionBadge.TabStop = false;
        _sessionBadge.Tag = "accent";
        _sessionBadge.Font = GetCachedFont(8F, bold: true);
        _sessionBadge.Margin = new Padding(0, 0, 0, 5);
        layout.Controls.Add(_sessionBadge, 0, 1);

        // Go live / Stop sit above the status block so they stay in the short
        // session-card viewport at 1100×760 / 880×640 without relying on scroll.
        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            WrapContents = false,
            FlowDirection = FlowDirection.LeftToRight,
            Margin = new Padding(0, 0, 0, 4),
            Padding = new Padding(0),
            Tag = "surface"
        };

        _startButton.Text = "Go live";
        _startButton.Name = "startStreamButton";
        _startButton.Tag = "primary";
        _startButton.AutoSize = true;
        _startButton.MinimumSize = new Size(142, 38);
        _startButton.Margin = new Padding(0, 0, 8, 0);
        _startButton.TabIndex = 0;
        _startButton.AccessibleName = "Go live";
        _startButton.AccessibleDescription = "Validates inputs and starts publishing or local recording. Stream keys are never persisted.";
        _startButton.Click += async (_, _) => await StartStreamAsync();

        _saveACopyToggle = new CheckBox
        {
            Name = "saveACopyCheckBox",
            Text = "Save a copy",
            AutoSize = true,
            Margin = new Padding(0, 8, 8, 0),
            Tag = "surface",
            TabIndex = 1,
            AccessibleName = "Save a copy",
            AccessibleDescription = "Also write a local MP4 beside Go live, or record-only when destination is Record to this PC."
        };
        _saveACopyToggle.CheckedChanged += (_, _) =>
        {
            if (OutputDestination.IsRecordOnly(_destinationBox.SelectedItem?.ToString()))
            {
                _saveACopyToggle.Checked = true;
            }

            RefreshValidation();
        };

        _stopButton.Text = "Stop";
        _stopButton.Name = "stopStreamButton";
        _stopButton.Tag = "secondary";
        _stopButton.AutoSize = true;
        _stopButton.MinimumSize = new Size(82, 38);
        _stopButton.Enabled = false;
        _stopButton.Margin = new Padding(0);
        _stopButton.TabIndex = 2;
        _stopButton.AccessibleName = "Stop stream";
        _stopButton.AccessibleDescription = "Stops the stream service. Stop is idempotent.";
        _stopButton.Click += async (_, _) => await StopStreamAsync();

        buttons.Controls.Add(_startButton);
        buttons.Controls.Add(_saveACopyToggle);
        buttons.Controls.Add(_stopButton);
        layout.Controls.Add(buttons, 0, 2);

        _sessionStatus.Text = "Ready — enter a stream key to start.";
        _sessionStatus.Name = "sessionStatusLabel";
        _sessionStatus.Dock = DockStyle.Top;
        _sessionStatus.AutoSize = false;
        _sessionStatus.Height = 48;
        _sessionStatus.TextAlign = ContentAlignment.MiddleLeft;
        _sessionStatus.Margin = new Padding(0, 0, 0, 6);
        _sessionStatus.AccessibleName = "Session status";
        _sessionStatus.AccessibleDescription = "Shows lifecycle state without echoing destinations or stream keys.";
        layout.Controls.Add(_sessionStatus, 0, 3);

        _footerLabel.Text = "Non-secret preferences are saved; stream keys are never written to disk.";
        _footerLabel.AutoSize = true;
        _footerLabel.Dock = DockStyle.Top;
        _footerLabel.MaximumSize = new Size(220, 0);
        _footerLabel.UseMnemonic = false;
        _footerLabel.TabStop = false;
        _footerLabel.Tag = "muted";
        _footerLabel.Font = GetCachedFont(8F, bold: false);
        _footerLabel.Margin = new Padding(0, 2, 0, 0);
        layout.Controls.Add(_footerLabel, 0, 4);

        card.Controls.Add(layout);
        return card;
    }

    private Control BuildActivityCard()
    {
        var card = CreateCardPanel();
        card.Padding = new Padding(16, 12, 16, 12);

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Tag = "surface"
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 22F));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        var title = CreateLabel("ACTIVITY", "heading", 8F, bold: true);
        title.Margin = new Padding(0);

        _activityLabel.Text = "No activity yet.";
        _activityLabel.Name = "activityLabel";
        _activityLabel.Dock = DockStyle.Fill;
        _activityLabel.AutoSize = false;
        _activityLabel.TextAlign = ContentAlignment.MiddleLeft;
        _activityLabel.Margin = new Padding(0);
        _activityLabel.Tag = "muted";
        _activityLabel.Font = GetCachedFont(8F, bold: false);
        _activityLabel.AccessibleName = "Activity area";

        layout.Controls.Add(title, 0, 0);
        layout.Controls.Add(_activityLabel, 0, 1);
        card.Controls.Add(layout);
        return card;
    }

    private void LoadPreferencesIntoUi()
    {
        var preferences = ConfigurationService.Load();
        var destination = string.IsNullOrWhiteSpace(preferences.Destination)
            ? OutputDestination.InferFromServerUrl(preferences.ServerUrl)
            : preferences.Destination;
        var destinationIndex = _destinationBox.Items.IndexOf(destination);
        _suppressDestinationUi = true;
        try
        {
            _destinationBox.SelectedIndex = destinationIndex >= 0
                ? destinationIndex
                : _destinationBox.Items.IndexOf(OutputDestination.LocalTest);
        }
        finally
        {
            _suppressDestinationUi = false;
        }

        _urlBox.Text = string.IsNullOrWhiteSpace(preferences.ServerUrl)
            ? OutputDestination.SuggestedServerUrl(_destinationBox.SelectedItem?.ToString()) ?? "rtmp://localhost/live"
            : preferences.ServerUrl;

        _saveACopyToggle.Checked = preferences.RecordLocally
            || OutputDestination.IsRecordOnly(_destinationBox.SelectedItem?.ToString());
        _recordPathBox.Text = string.IsNullOrWhiteSpace(preferences.LocalRecordingPath)
            ? LocalRecordingPaths.DefaultRecordingPath()
            : preferences.LocalRecordingPath;

        // Blank/unknown saved encoder → x264, NOT Auto.
        var encoder = EncoderLabels.NormalizeSaved(preferences.Encoder);
        var encoderIndex = -1;
        for (var i = 0; i < _encoderBox.Items.Count; i++)
        {
            if (string.Equals(_encoderBox.Items[i]?.ToString(), encoder, StringComparison.OrdinalIgnoreCase))
            {
                encoderIndex = i;
                break;
            }
        }

        if (encoderIndex < 0)
        {
            for (var i = 0; i < _encoderBox.Items.Count; i++)
            {
                if (string.Equals(_encoderBox.Items[i]?.ToString(), EncoderLabels.X264, StringComparison.OrdinalIgnoreCase))
                {
                    encoderIndex = i;
                    break;
                }
            }
        }

        _encoderBox.SelectedIndex = encoderIndex >= 0 ? encoderIndex : 0;

        var bitrate = preferences.BitrateKbps;
        if (bitrate < StreamConfigValidator.MinBitrateKbps) bitrate = StreamConfigValidator.MinBitrateKbps;
        if (bitrate > StreamConfigValidator.MaxBitrateKbps) bitrate = StreamConfigValidator.MaxBitrateKbps;
        _bitrateBox.Value = bitrate;

        var alsoSendTo = string.IsNullOrWhiteSpace(preferences.AlsoSendTo)
            ? DualOutput.Off
            : preferences.AlsoSendTo;
        var alsoIndex = _alsoSendToBox.Items.IndexOf(alsoSendTo);
        _suppressAlsoSendToUi = true;
        try
        {
            _alsoSendToBox.SelectedIndex = alsoIndex >= 0 ? alsoIndex : 0;
        }
        finally
        {
            _suppressAlsoSendToUi = false;
        }

        _alsoUrlBox.Text = string.IsNullOrWhiteSpace(preferences.AlsoServerUrl)
            ? OutputDestination.SuggestedServerUrl(alsoSendTo) ?? string.Empty
            : preferences.AlsoServerUrl;

        _replayBufferToggle.Checked = preferences.ReplayBufferEnabled;
        var replaySeconds = ReplayBuffer.ClampSeconds(
            preferences.ReplayBufferSeconds <= 0 ? ReplayBuffer.DefaultSeconds : preferences.ReplayBufferSeconds);
        _replaySecondsBox.Value = replaySeconds;
        _virtualCameraToggle.Checked = preferences.VirtualCameraEnabled;
        _studioModeToggle.Checked = preferences.StudioModeEnabled;
        var transitionIndex = _studioTransitionBox.Items.IndexOf(
            StudioMode.DisplayName(StudioMode.ParseTransition(preferences.StudioTransition)));
        _studioTransitionBox.SelectedIndex = transitionIndex >= 0 ? transitionIndex : 0;
        _hotkeyGoLiveBox.Text = string.IsNullOrWhiteSpace(preferences.HotkeyGoLive) ? "F9" : preferences.HotkeyGoLive;
        _hotkeyStopBox.Text = string.IsNullOrWhiteSpace(preferences.HotkeyStop) ? "F10" : preferences.HotkeyStop;
        _hotkeyMuteBox.Text = string.IsNullOrWhiteSpace(preferences.HotkeyMute) ? "F8" : preferences.HotkeyMute;
        _hotkeyLayoutBox.Text = string.IsNullOrWhiteSpace(preferences.HotkeyLayoutSwitch)
            ? "F7"
            : preferences.HotkeyLayoutSwitch;

        ApplyDestinationUiState();
        ApplyAlsoSendToUiState();
        ApplyReplayBufferUiState();
        ApplyStudioModeUiState();
        RebuildHotkeyDispatcher();
        SyncReplayAndVirtualCameraServices();

        if (preferences.LastSavedUtc is { } saved)
        {
            _activityLabel.Text = $"Loaded non-secret preferences (saved {saved.ToLocalTime():yyyy-MM-dd HH:mm}).";
        }
    }

    private void WireValidation()
    {
        _urlBox.TextChanged += (_, _) => RefreshValidation();
        _keyBox.TextChanged += (_, _) => RefreshValidation();
        _alsoUrlBox.TextChanged += (_, _) => RefreshValidation();
        _alsoKeyBox.TextChanged += (_, _) => RefreshValidation();
        _encoderBox.SelectedIndexChanged += (_, _) => RefreshValidation();
        _bitrateBox.ValueChanged += (_, _) => RefreshValidation();
        _recordPathBox.TextChanged += (_, _) => RefreshValidation();
        _replayBufferToggle.CheckedChanged += (_, _) =>
        {
            SyncReplayAndVirtualCameraServices();
            RefreshValidation();
        };
        _replaySecondsBox.ValueChanged += (_, _) =>
        {
            SyncReplayAndVirtualCameraServices();
            RefreshValidation();
        };
        _virtualCameraToggle.CheckedChanged += (_, _) =>
        {
            SyncReplayAndVirtualCameraServices();
            RefreshValidation();
        };
        _studioTransitionBox.SelectedIndexChanged += (_, _) => ApplyStudioModeUiState();
        _hotkeyGoLiveBox.TextChanged += (_, _) => RebuildHotkeyDispatcher();
        _hotkeyStopBox.TextChanged += (_, _) => RebuildHotkeyDispatcher();
        _hotkeyMuteBox.TextChanged += (_, _) => RebuildHotkeyDispatcher();
        _hotkeyLayoutBox.TextChanged += (_, _) => RebuildHotkeyDispatcher();
        _streamService.Lanes.Changed += () =>
        {
            if (IsHandleCreated && !IsDisposed)
            {
                BeginInvoke(UpdateLaneStatusLabels);
            }
        };
    }

    private void OnDestinationChanged()
    {
        if (_suppressDestinationUi)
        {
            return;
        }

        var destination = _destinationBox.SelectedItem?.ToString() ?? OutputDestination.CustomRtmp;
        var suggested = OutputDestination.SuggestedServerUrl(destination);
        if (suggested is not null)
        {
            _urlBox.Text = suggested;
        }

        if (OutputDestination.IsRecordOnly(destination))
        {
            _saveACopyToggle.Checked = true;
        }

        ApplyDestinationUiState();
        RefreshValidation();
    }

    private void ApplyDestinationUiState()
    {
        var destination = _destinationBox.SelectedItem?.ToString() ?? OutputDestination.LocalTest;
        var recordOnly = OutputDestination.IsRecordOnly(destination);
        var protocol = OutputDestination.ProtocolLabel(destination);
        var editing = _destinationBox.Enabled;
        _urlLabel.Text = recordOnly
            ? "SERVER URL (NOT USED)"
            : $"SERVER URL · {protocol}";
        _urlBox.Enabled = editing && !recordOnly;
        _keyBox.Enabled = editing && !recordOnly;
        _destinationHonestyLabel.Visible =
            OutputDestination.ResolveProtocol(destination) is OutputProtocol.Srt or OutputProtocol.Whip;
        if (recordOnly)
        {
            _saveACopyToggle.Checked = true;
        }

        ApplyAlsoSendToUiState();
    }

    private void OnAlsoSendToChanged()
    {
        if (_suppressAlsoSendToUi)
        {
            return;
        }

        var also = _alsoSendToBox.SelectedItem?.ToString() ?? DualOutput.Off;
        var suggested = OutputDestination.SuggestedServerUrl(also);
        if (suggested is not null)
        {
            _alsoUrlBox.Text = suggested;
        }

        if (DualOutput.IsEnabled(also) && !_verticalToggle.Checked)
        {
            _verticalToggle.Checked = true;
        }

        ApplyAlsoSendToUiState();
        RefreshValidation();
    }

    private void ApplyAlsoSendToUiState()
    {
        var also = _alsoSendToBox.SelectedItem?.ToString() ?? DualOutput.Off;
        var enabled = DualOutput.IsEnabled(also);
        var editing = _destinationBox.Enabled;
        _alsoHonestyLabel.Visible = enabled;
        _alsoUrlLabel.Visible = enabled;
        _alsoUrlBox.Visible = enabled;
        _alsoKeyLabel.Visible = enabled;
        _alsoKeyBox.Visible = enabled;
        _alsoLaneStatusLabel.Visible = enabled;
        _alsoUrlBox.Enabled = editing && enabled;
        _alsoKeyBox.Enabled = editing && enabled;
        if (enabled)
        {
            var protocol = OutputDestination.ProtocolLabel(also);
            _alsoUrlLabel.Text = $"ALSO SERVER URL · {protocol}";
        }

        UpdateLaneStatusLabels();
    }

    private void UpdateLaneStatusLabels()
    {
        _primaryLaneStatusLabel.Text = _streamService.Lanes.Primary.StatusLine();
        if (_streamService.Lanes.Also is { } also)
        {
            _alsoLaneStatusLabel.Text = also.StatusLine();
            _alsoLaneStatusLabel.Visible = true;
        }
        else if (DualOutput.IsEnabled(_alsoSendToBox.SelectedItem?.ToString()))
        {
            var label = _alsoSendToBox.SelectedItem?.ToString() ?? DualOutput.AlsoSendToLabel;
            _alsoLaneStatusLabel.Text = $"{label} (Vertical): Stopped";
            _alsoLaneStatusLabel.Visible = true;
        }
        else
        {
            _alsoLaneStatusLabel.Text = "Also send to (Vertical): Off";
            _alsoLaneStatusLabel.Visible = false;
        }
    }

    private StreamConfig ReadConfigFromUi()
    {
        var mic = _micBox.SelectedItem as EndpointItem;
        var loop = _loopbackBox.SelectedItem as EndpointItem;
        var windowsCapture = _inputKindBox.SelectedIndex == 1;
        var destination = _destinationBox.SelectedItem?.ToString() ?? OutputDestination.LocalTest;
        var recordOnly = OutputDestination.IsRecordOnly(destination);
        var alsoSendTo = _alsoSendToBox.SelectedItem?.ToString() ?? DualOutput.Off;
        return new StreamConfig
        {
            ServerUrl = _urlBox.Text.Trim(),
            StreamKey = _keyBox.Text,
            Encoder = _encoderBox.Text,
            BitrateKbps = (int)_bitrateBox.Value,
            Destination = destination,
            RecordLocally = recordOnly || _saveACopyToggle.Checked,
            LocalRecordingPath = LocalRecordingPaths.PathToPersist(_recordPathBox.Text),
            AlsoSendTo = alsoSendTo,
            AlsoServerUrl = _alsoUrlBox.Text.Trim(),
            AlsoStreamKey = _alsoKeyBox.Text,
            InputKind = windowsCapture ? CaptureInputKind.WindowsCapture : CaptureInputKind.Synthetic,
            CaptureSourceDisplayName = _selectedCaptureName,
            MicrophoneDeviceId = mic?.Id,
            LoopbackDeviceId = loop?.Id,
            CaptureWidth = _selectedCaptureItem?.Size.Width > 0 ? _selectedCaptureItem.Size.Width : 1280,
            CaptureHeight = _selectedCaptureItem?.Size.Height > 0 ? _selectedCaptureItem.Size.Height : 720,
            ReplayBufferEnabled = _replayBufferToggle.Checked,
            ReplayBufferSeconds = (int)_replaySecondsBox.Value,
            VirtualCameraEnabled = _virtualCameraToggle.Checked,
            StudioModeEnabled = _studioModeToggle.Checked,
            StudioTransition = StudioMode.ParseTransition(_studioTransitionBox.SelectedItem?.ToString()),
            HotkeyGoLive = _hotkeyGoLiveBox.Text.Trim(),
            HotkeyStop = _hotkeyStopBox.Text.Trim(),
            HotkeyMute = _hotkeyMuteBox.Text.Trim(),
            HotkeyLayoutSwitch = _hotkeyLayoutBox.Text.Trim()
        };
    }

    private void SyncReplayAndVirtualCameraServices()
    {
        if (_replayBufferToggle.Checked)
        {
            _streamService.Replay.Enable((int)_replaySecondsBox.Value);
        }
        else
        {
            _streamService.Replay.Disable();
        }

        if (_virtualCameraToggle.Checked)
        {
            _streamService.VirtualCamera.Enable();
            _ = _streamService.VirtualCamera.TryStart(out _);
        }
        else
        {
            _streamService.VirtualCamera.Disable();
        }
    }

    private void RebuildHotkeyDispatcher()
    {
        EnsureLocalControlSurface();
        var hotkeys = new StudioHotkeys
        {
            GoLive = string.IsNullOrWhiteSpace(_hotkeyGoLiveBox.Text) ? "F9" : _hotkeyGoLiveBox.Text.Trim(),
            Stop = string.IsNullOrWhiteSpace(_hotkeyStopBox.Text) ? "F10" : _hotkeyStopBox.Text.Trim(),
            Mute = string.IsNullOrWhiteSpace(_hotkeyMuteBox.Text) ? "F8" : _hotkeyMuteBox.Text.Trim(),
            LayoutSwitch = string.IsNullOrWhiteSpace(_hotkeyLayoutBox.Text) ? "F7" : _hotkeyLayoutBox.Text.Trim()
        };
        _hotkeyDispatcher = new HotkeyDispatcher(hotkeys, _localControl!);
    }

    private void EnsureLocalControlSurface()
    {
        _localControl = new LocalControlSurface(
            goLive: ExecuteGoLiveFromHotkey,
            stop: ExecuteStopFromHotkey,
            mixer: _streamService.Mixer,
            layouts: _streamService.Layouts,
            status: () => _streamService.Status,
            loadWarningPlain: () => _loadWarning.PlainText,
            afterMuteChanged: SyncMixerMuteUiFromControlSurface,
            afterLayoutChanged: SyncLayoutUiFromControlSurface);
    }

    private void SyncMixerMuteUiFromControlSurface()
    {
        void Apply()
        {
            var micBox = Controls.Find("micMixerMuteCheckBox", true).OfType<CheckBox>().FirstOrDefault();
            if (micBox is not null)
            {
                micBox.Checked = _streamService.Mixer.Microphone.IsMuted;
            }

            var desktopBox = Controls.Find("desktopMixerMuteCheckBox", true).OfType<CheckBox>().FirstOrDefault();
            if (desktopBox is not null)
            {
                desktopBox.Checked = _streamService.Mixer.Desktop.IsMuted;
            }
        }

        if (IsHandleCreated && InvokeRequired)
        {
            BeginInvoke(Apply);
        }
        else
        {
            Apply();
        }
    }

    private void SyncLayoutUiFromControlSurface()
    {
        void Apply()
        {
            var current = _streamService.Layouts.Current;
            _suppressLayoutUi = true;
            try
            {
                for (var i = 0; i < _layoutBox.Items.Count; i++)
                {
                    if (_layoutBox.Items[i] is NamedLayoutCatalog.Entry entry && entry.Kind == current)
                    {
                        _layoutBox.SelectedIndex = i;
                        break;
                    }
                }
            }
            finally
            {
                _suppressLayoutUi = false;
            }

            _layoutHonestyLabel.Text = _streamService.Layouts.HonestyNote;
        }

        if (IsHandleCreated && InvokeRequired)
        {
            BeginInvoke(Apply);
        }
        else
        {
            Apply();
        }
    }

    /// <summary>Test hook for Advanced hotkey dispatch without synthesizing Win32 key messages.</summary>
    internal bool ProcessHotkeyForTests(Keys key, Keys modifiers) =>
        _hotkeyDispatcher?.TryHandle(key, modifiers) ?? false;

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        var key = keyData & Keys.KeyCode;
        var modifiers = keyData & (Keys.Control | Keys.Shift | Keys.Alt);
        if (_hotkeyDispatcher is not null && _hotkeyDispatcher.TryHandle(key, modifiers))
        {
            return true;
        }

        return base.ProcessCmdKey(ref msg, keyData);
    }

    private void ExecuteGoLiveFromHotkey()
    {
        if (_startButton.Enabled && !_startRequested)
        {
            _ = StartStreamAsync();
        }
    }

    private void ExecuteStopFromHotkey()
    {
        if (_stopButton.Enabled)
        {
            _ = StopStreamAsync();
        }
    }

    private void ExecuteMuteToggleFromHotkey()
    {
        EnsureLocalControlSurface();
        _localControl!.ToggleMute();
    }

    private void ExecuteLayoutSwitchFromHotkey()
    {
        EnsureLocalControlSurface();
        _localControl!.SwitchLayout();
    }

    private void RefreshValidation()
    {
        if (_startRequested || _streamService.Status is StreamStatus.Starting or StreamStatus.Running or StreamStatus.Reconnecting)
        {
            return;
        }

        var config = ReadConfigFromUi();
        if (!StreamConfigValidator.TryValidate(config, out var problem))
        {
            _startButton.Enabled = false;
            _sessionStatus.Text = problem!;
            return;
        }

        if (config.InputKind == CaptureInputKind.WindowsCapture)
        {
            if (!WgcCapability.IsSupported())
            {
                _startButton.Enabled = false;
                _sessionStatus.Text = WgcCapability.Describe();
                return;
            }

            if (_selectedCaptureItem is null)
            {
                _startButton.Enabled = false;
                _sessionStatus.Text = "Pick a display or window before starting Windows Capture.";
                return;
            }
        }

        _startButton.Enabled = true;
        if (_streamService.Status == StreamStatus.Failed && !string.IsNullOrWhiteSpace(_streamService.LastFailure))
        {
            _sessionStatus.Text = DiagnosticRedactor.Redact(_streamService.LastFailure, config.StreamKey);
        }
        else
        {
            _sessionStatus.Text = "Ready";
        }
    }

    private async Task StartStreamAsync()
    {
        var config = ReadConfigFromUi();
        if (!StreamConfigValidator.TryValidate(config, out var problem))
        {
            _sessionStatus.Text = problem!;
            _startButton.Enabled = false;
            return;
        }

        if (_startRequested || _streamService.Status is StreamStatus.Starting or StreamStatus.Running or StreamStatus.Reconnecting)
        {
            _sessionStatus.Text = "Stream is already starting or running.";
            return;
        }

        CaptureSession? captureSession = null;
        if (config.InputKind == CaptureInputKind.WindowsCapture)
        {
            if (_selectedCaptureItem is null)
            {
                _sessionStatus.Text = "Pick a display or window before starting Windows Capture.";
                return;
            }

            try
            {
                captureSession = CaptureSessionFactory.Create(
                    _selectedCaptureItem,
                    config.MicrophoneDeviceId,
                    config.LoopbackDeviceId,
                    mixer: _streamService.Mixer);
                config.CaptureWidth = Math.Max(1, _selectedCaptureItem.Size.Width);
                config.CaptureHeight = Math.Max(1, _selectedCaptureItem.Size.Height);
            }
            catch (Exception ex)
            {
                _sessionStatus.Text = DiagnosticRedactor.RedactException(ex, config.StreamKey);
                return;
            }
        }

        _startRequested = true;
        var generation = ++_uiGeneration;
        SetEditingEnabled(false);
        _startButton.Enabled = false;
        _stopButton.Enabled = true;
        _sessionStatus.Text = "Starting…";
        _activityLabel.Text = "Launch requested (arguments redacted).";

        try
        {
            try
            {
                ConfigurationService.Save(config);
            }
            catch (Exception saveEx) when (saveEx is IOException or UnauthorizedAccessException)
            {
                // Preferences are non-essential; a read-only install dir must not block streaming.
                _activityLabel.Text = "Could not save preferences; continuing with start.";
            }

            await _streamService.StartAsync(config, CancellationToken.None, captureSession, ownsCaptureSession: true)
                .ConfigureAwait(true);
            // Ownership transfers only while Starting/Running/Reconnecting; otherwise dispose locally.
            if (_streamService.Status is StreamStatus.Starting or StreamStatus.Running or StreamStatus.Reconnecting)
            {
                captureSession = null;
            }
        }
        catch (Exception ex)
        {
            if (generation != _uiGeneration) return;
            _sessionStatus.Text = DiagnosticRedactor.RedactException(ex, config.StreamKey);
            _activityLabel.Text = "Start failed.";
            SetEditingEnabled(true);
            _stopButton.Enabled = false;
            RefreshValidation();
        }
        finally
        {
            if (captureSession is not null)
            {
                try { await captureSession.DisposeAsync().ConfigureAwait(true); } catch { /* ignore */ }
            }

            _startRequested = false;
        }

        if (generation != _uiGeneration) return;

        if (!string.IsNullOrWhiteSpace(_streamService.LaunchArgumentsRedacted))
        {
            _activityLabel.Text = "Launch args: " + _streamService.LaunchArgumentsRedacted;
        }

        ApplyStatusToUi(_streamService.Status, config.StreamKey);
    }

    private async Task StopStreamAsync()
    {
        var generation = ++_uiGeneration;
        _stopButton.Enabled = false;
        _sessionStatus.Text = "Stopping…";

        try
        {
            await _streamService.StopAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            if (generation != _uiGeneration) return;
            _sessionStatus.Text = DiagnosticRedactor.RedactException(ex, _keyBox.Text);
        }

        if (generation != _uiGeneration) return;
        ApplyStatusToUi(StreamStatus.Stopped, _keyBox.Text);
    }

    private void OnStreamStatusChanged(StreamStatus status)
    {
        if (IsDisposed) return;
        if (InvokeRequired)
        {
            BeginInvoke(() => OnStreamStatusChanged(status));
            return;
        }

        ApplyStatusToUi(status, _keyBox.Text);
        UpdateLaneStatusLabels();
    }

    private void ApplyStatusToUi(StreamStatus status, string? streamKey)
    {
        var failure = DiagnosticRedactor.Redact(_streamService.LastFailure, streamKey);
        _sessionStatus.Text = status switch
        {
            StreamStatus.Starting => "Starting…",
            StreamStatus.Running => "Running"
                + (string.IsNullOrWhiteSpace(_streamService.LastCaptureBridgeSummary)
                    ? string.Empty
                    : " · " + _streamService.LastCaptureBridgeSummary) + ".",
            StreamStatus.Failed => string.IsNullOrWhiteSpace(failure) ? "Failed" : $"Failed: {failure}",
            StreamStatus.Reconnecting => "Reconnecting…",
            _ => "Stopped"
        };

        var busy = status is StreamStatus.Starting or StreamStatus.Running or StreamStatus.Reconnecting
                   || _streamService.Lanes.AnyBusy;
        SetEditingEnabled(!busy);
        _stopButton.Enabled = busy || status == StreamStatus.Failed || _streamService.Lanes.Primary.Status == StreamStatus.Failed
                              || _streamService.Lanes.Also?.Status == StreamStatus.Failed;
        UpdateLaneStatusLabels();
        if (!busy)
        {
            RefreshValidation();
        }
    }

    private void SetEditingEnabled(bool enabled)
    {
        _destinationBox.Enabled = enabled;
        _alsoSendToBox.Enabled = enabled;
        _saveACopyToggle.Enabled = enabled;
        _recordPathBox.Enabled = enabled;
        _settingsAdvancedToggle.Enabled = enabled;
        _replayBufferToggle.Enabled = enabled;
        _virtualCameraToggle.Enabled = enabled;
        _studioModeToggle.Enabled = enabled;
        _hotkeyGoLiveBox.Enabled = enabled;
        _hotkeyStopBox.Enabled = enabled;
        _hotkeyMuteBox.Enabled = enabled;
        _hotkeyLayoutBox.Enabled = enabled;
        _encoderBox.Enabled = enabled;
        _bitrateBox.Enabled = enabled;
        _inputKindBox.Enabled = enabled;
        _micBox.Enabled = enabled;
        _loopbackBox.Enabled = enabled;
        _pickSourceButton.Enabled = enabled;
        if (enabled)
        {
            ApplyDestinationUiState();
            ApplyReplayBufferUiState();
            ApplyStudioModeUiState();
        }
        else
        {
            _urlBox.Enabled = false;
            _keyBox.Enabled = false;
            _alsoUrlBox.Enabled = false;
            _alsoKeyBox.Enabled = false;
            _replaySecondsBox.Enabled = false;
            _studioTransitionBox.Enabled = false;
        }
    }

    private void ApplyTheme()
    {
        var theme = _isLightTheme ? LightTheme : DarkTheme;
        BackColor = theme.Background;
        ForeColor = theme.Foreground;
        ApplyThemeToControl(_root, theme);
        _previewSurface?.ApplyTheme(theme.Preview, theme.Muted);
        _layerInspector?.ApplyTheme(theme.Surface, theme.Elevated, theme.Foreground, theme.Muted, theme.Input, theme.Border);
        _audioMixerStrip?.ApplyTheme(theme.Surface, theme.Elevated, theme.Foreground, theme.Muted, theme.Input, theme.Border);
    }

    private static void ApplyThemeToControl(Control control, ThemeColors theme)
    {
        var role = control.Tag as string;

        if (control is Label label)
        {
            label.BackColor = Color.Transparent;
            label.ForeColor = role switch
            {
                "muted" => theme.Muted,
                "accent" => theme.Accent,
                _ => theme.Foreground
            };
        }
        else if (control is Button button)
        {
            button.UseVisualStyleBackColor = false;
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderColor = theme.Border;
            button.FlatAppearance.BorderSize = role == "primary" ? 0 : 1;
            button.BackColor = role == "primary" ? theme.Accent : theme.Elevated;
            button.ForeColor = role == "primary" ? theme.AccentText : theme.Foreground;
        }
        else if (control is TextBox textBox)
        {
            textBox.BackColor = theme.Input;
            textBox.ForeColor = theme.Foreground;
        }
        else if (control is ComboBox comboBox)
        {
            comboBox.BackColor = theme.Input;
            comboBox.ForeColor = theme.Foreground;
        }
        else if (control is NumericUpDown numericUpDown)
        {
            numericUpDown.BackColor = theme.Input;
            numericUpDown.ForeColor = theme.Foreground;
        }
        else if (control is Panel)
        {
            control.BackColor = role switch
            {
                "surface" => theme.Surface,
                "elevated" => theme.Elevated,
                "preview" => theme.Preview,
                _ => theme.Background
            };
        }

        foreach (Control child in control.Controls)
        {
            ApplyThemeToControl(child, theme);
        }
    }

    private static Panel CreateCardPanel() => new()
    {
        Dock = DockStyle.Fill,
        Padding = new Padding(18),
        Tag = "surface",
        AccessibleRole = AccessibleRole.Grouping
    };

    private Label CreateLabel(string text, string role, float size, bool bold = false) => new()
    {
        Text = text,
        AutoSize = true,
        UseMnemonic = false,
        TabStop = false,
        Tag = role,
        Font = GetCachedFont(size, bold),
        AccessibleName = text
    };

    private Font GetCachedFont(float size, bool bold)
    {
        var key = (size, bold);
        if (_fontCache.TryGetValue(key, out var existing))
        {
            return existing;
        }

        var font = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Point);
        _fontCache[key] = font;
        return font;
    }

    private sealed record ThemeColors(
        Color Background,
        Color Surface,
        Color Elevated,
        Color Foreground,
        Color Muted,
        Color Accent,
        Color AccentText,
        Color Input,
        Color Border,
        Color Preview);
}
