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
    private readonly Dictionary<(float Size, bool Bold), Font> _fontCache = new();
    private readonly StreamService _streamService;
    private bool _phoneLayersExplicitlyUnbound;

    internal StreamService SessionService => _streamService;
    private readonly TableLayoutPanel _root = new();
    private readonly Button _themeButton = new();
    private readonly Label _sessionStatus = new();
    private readonly Label _activityLabel = new();
    private readonly Label _sessionBadge = new();
    private readonly Label _footerLabel = new();
    private readonly Button _startButton = new();
    private readonly Button _stopButton = new();
    private readonly Button _stepDownButton = new();
    private readonly Label _healthStatus = new();
    private TextBox _urlBox = null!;
    private TextBox _keyBox = null!;
    private CheckBox _saveStreamKeyToggle = null!;
    private CheckBox _saveAlsoStreamKeyToggle = null!;
    private bool _suppressStreamKeyPersist;
    private bool _primaryKeyRestoreUnresolved;
    private bool _alsoKeyRestoreUnresolved;
    private string? _primaryKeySaveNotice;
    private string? _alsoKeySaveNotice;
    private Label _alsoSendToLabel = null!;
    private ComboBox _alsoSendToBox = null!;
    private Label _alsoHonestyLabel = null!;
    private Label _alsoUrlLabel = null!;
    private TextBox _alsoUrlBox = null!;
    private Label _alsoKeyLabel = null!;
    private TextBox _alsoKeyBox = null!;
    private Label _primaryLaneStatusLabel = null!;
    private Label _alsoLaneStatusLabel = null!;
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
    private TextBox _hotkeySaveReplayBox = null!;
    private TextBox _hotkeyTakeBox = null!;
    private Button _saveReplayButton = null!;
    private Button _studioTakeButton = null!;
    private Label _studioPreviewLabel = null!;
    private Label _studioProgramLabel = null!;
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
    private LocalLanHttpServer? _lanServer;
    private IUiThreadDispatcher? _remoteDispatcher;
    private readonly LoadWarningHolder _loadWarning = new();
    private ComboBox _platformBox = null!;
    private Label _destinationHonestyLabel = null!;
    private Label _keyLabel = null!;
    private CheckBox _advancedToggle = null!;
    private CheckBox _recordToggle = null!;
    private CheckBox _saveACopyToggle = null!;
    private TextBox _recordPathBox = null!;
    private TextBox _tlsCaBox = null!;
    private CheckBox _tlsVerifyToggle = null!;
    private Label _captureSourceLabel = null!;
    private Label _urlLabel = null!;
    private Label _encoderLabel = null!;
    private Label _inputLabel = null!;
    private Label _wgcStatusLabel = null!;
    private Label _recordPathLabel = null!;
    private Label _tlsCaLabel = null!;
    private Button _pickSourceButton = null!;
    private Button _privacyOffButton = null!;
    private HonestPreviewSurface _previewSurface = null!;
    private LayerInspectorPanel _layerInspector = null!;
    private AudioMixerStripPanel _audioMixerStrip = null!;
    private CheckBox _verticalToggle = null!;
    private Label _verticalHonestyLabel = null!;
    private ComboBox _layoutBox = null!;
    private Label _layoutHonestyLabel = null!;
    private bool _suppressCameraUi;
    private bool _suppressLayoutUi;
    private GraphicsCaptureItem? _selectedCaptureItem;
    private string? _selectedCaptureName;
    private bool _isLightTheme;
    private bool _startRequested;
    private int _uiGeneration;
    private bool _suppressPlatformUrlWrite;
    private bool _suppressAlsoSendToUi;

    /// <summary>When true, skips the first-run modal (unit layout tests / automation).</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    [System.ComponentModel.Browsable(false)]
    public bool SuppressFirstRunGuide { get; set; }

    public MainForm()
        : this(new StreamService())
    {
    }

    internal MainForm(StreamService streamService)
    {
        _streamService = streamService ?? throw new ArgumentNullException(nameof(streamService));
        Text = "PulseCast";
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(880, 640);
        AutoScroll = true;
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = GetCachedFont(9F, bold: false);
        DoubleBuffered = true;
        KeyPreview = true;
        BackColor = AppTheme.Dark.Background;
        ForeColor = AppTheme.Dark.Foreground;
        ClampInitialSizeToWorkingArea(new Size(1180, 780));

        _root.Dock = DockStyle.Fill;
        _root.BackColor = AppTheme.Dark.Background;
        _root.Padding = AppTheme.RootPadding;
        _root.ColumnCount = 1;
        _root.RowCount = 4;
        _root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        _root.RowStyles.Add(new RowStyle(SizeType.Absolute, AppTheme.HeaderHeight));
        // Milestone 5.5: preview-first shell; Output / Sources / Session orbit below.
        // OUTPUT card keeps AutoScroll so Pick/Privacy remain reachable on short heights.
        _root.RowStyles.Add(new RowStyle(SizeType.Percent, AppTheme.PreviewRowPercent));
        _root.RowStyles.Add(new RowStyle(SizeType.Percent, AppTheme.WorkspaceRowPercent));
        _root.RowStyles.Add(new RowStyle(SizeType.Percent, AppTheme.ActivityRowPercent));
        _root.Tag = "background";

        _root.Controls.Add(BuildHeader(), 0, 0);
        _root.Controls.Add(BuildPreviewCard(), 0, 1);
        _root.Controls.Add(BuildWorkspace(), 0, 2);
        _root.Controls.Add(BuildActivityCard(), 0, 3);
        Controls.Add(_root);

        LoadPreferencesIntoUi();
        WireValidation();
        _streamService.StatusChanged += OnStreamStatusChanged;
        _streamService.HealthChanged += OnHealthChanged;
        _streamService.Layouts.Changed += OnLayoutSessionChanged;
        FormClosing += OnFormClosingStopStream;

        ApplyTheme();
        RefreshValidation();
        ApplyAdvancedVisibility();
        Shown += OnShownEnsurePickVisible;
        Shown += OnShownRefreshEncoderLabels;
        Shown += OnShownMaybeFirstRun;
    }

    private void OnShownEnsurePickVisible(object? sender, EventArgs e)
    {
        Shown -= OnShownEnsurePickVisible;
        if (_streamService.Cameras.ProbesModesInBackground)
        {
            RefreshCameraAndPhoneUi();
        }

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
                    if (string.Equals(_encoderBox.Items[i]?.ToString(), EncoderLabels.Auto, StringComparison.OrdinalIgnoreCase))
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

    private async void OnShownMaybeFirstRun(object? sender, EventArgs e)
    {
        Shown -= OnShownMaybeFirstRun;
        try
        {
            if (SuppressFirstRunGuide)
            {
                return;
            }

            var prefs = ConfigurationService.Load();
            if (prefs.FirstRunCompleted)
            {
                return;
            }

            using var guide = new FirstRunGuideForm(_isLightTheme);
            var result = guide.ShowDialog(this);
            if (guide.RequestPickScreen)
            {
                await PickCaptureSourceAsync().ConfigureAwait(true);
            }

            if (!string.IsNullOrWhiteSpace(guide.SelectedMicrophoneId))
            {
                SelectMicrophoneById(guide.SelectedMicrophoneId);
            }

            if (result == DialogResult.OK || guide.Completed)
            {
                _suppressPlatformUrlWrite = true;
                try
                {
                    var destination = OutputDestination.FromPlatform(guide.SelectedPlatform, guide.SuggestedServerUrl);
                    var index = _platformBox.Items.IndexOf(destination);
                    if (index >= 0)
                    {
                        _platformBox.SelectedIndex = index;
                    }

                    if (!string.IsNullOrWhiteSpace(guide.SuggestedServerUrl))
                    {
                        _urlBox.Text = guide.SuggestedServerUrl;
                    }
                }
                finally
                {
                    _suppressPlatformUrlWrite = false;
                }

                // First-run implies Windows Capture for a real screen.
                _inputKindBox.SelectedIndex = 1;
            }

            try
            {
                ConfigurationService.MarkFirstRunCompleted();
            }
            catch (Exception)
            {
                // async void: a failed preference write must not tear down the UI thread.
                _activityLabel.Text = "Could not save first-run state.";
            }

            RefreshValidation();
            EnsurePickButtonVisibleInSettingsCard();
        }
        catch (Exception)
        {
            try
            {
                _activityLabel.Text = "First-run guide could not finish.";
            }
            catch (Exception)
            {
                // The form may already be closing.
            }
        }
    }

    private void SelectMicrophoneById(string id)
    {
        for (var i = 0; i < _micBox.Items.Count; i++)
        {
            if (_micBox.Items[i] is EndpointItem item &&
                string.Equals(item.Id, id, StringComparison.Ordinal))
            {
                _micBox.SelectedIndex = i;
                return;
            }
        }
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

        if (top < 0)
        {
            var scrolled = Math.Abs(card.AutoScrollPosition.Y);
            card.AutoScrollPosition = new Point(0, Math.Max(0, scrolled + top - 4));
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
    private bool _replaySaveInFlight;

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
            StopLanRemote();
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
            _streamService.HealthChanged -= OnHealthChanged;
            _streamService.Layouts.Changed -= OnLayoutSessionChanged;
            _streamService.Cameras.Changed -= OnCameraHubChanged;
            _hotkeyDispatcher?.Dispose();
            _hotkeyDispatcher = null;
            StopLanRemote();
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
            Name = "mainChromeHeader",
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 1,
            Margin = new Padding(0, 0, 0, AppTheme.SpaceMd),
            BackColor = AppTheme.Dark.Background,
            Tag = "background"
        };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42F));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 36F));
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

        var title = CreateLabel("PulseCast", "heading", 22F, bold: true);
        title.Name = "brandTitleLabel";
        title.Dock = DockStyle.Fill;
        title.AutoSize = false;
        title.AutoEllipsis = true;
        title.TextAlign = ContentAlignment.MiddleLeft;
        title.Margin = new Padding(0);
        title.AccessibleName = "PulseCast";
        var subtitle = CreateLabel("Simple streaming for Windows", "muted", 9F, bold: false);
        subtitle.Name = "brandSubtitleLabel";
        subtitle.Dock = DockStyle.Fill;
        subtitle.AutoSize = false;
        subtitle.TextAlign = ContentAlignment.MiddleLeft;
        subtitle.Margin = new Padding(1, 0, 0, 0);
        brand.Controls.Add(title, 0, 0);
        brand.Controls.Add(subtitle, 0, 1);

        var liveChrome = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Margin = new Padding(AppTheme.SpaceSm, 0, AppTheme.SpaceSm, 0),
            Tag = "background"
        };
        liveChrome.RowStyles.Add(new RowStyle(SizeType.Percent, 55F));
        liveChrome.RowStyles.Add(new RowStyle(SizeType.Percent, 45F));

        _sessionBadge.Text = "Ready";
        _sessionBadge.Name = "sessionBadgeLabel";
        _sessionBadge.AutoSize = false;
        _sessionBadge.Dock = DockStyle.Fill;
        _sessionBadge.UseMnemonic = false;
        _sessionBadge.TabStop = false;
        _sessionBadge.Tag = "accent";
        _sessionBadge.Font = GetCachedFont(10F, bold: true);
        _sessionBadge.TextAlign = ContentAlignment.MiddleCenter;
        _sessionBadge.Margin = new Padding(0);
        _sessionBadge.AccessibleName = "Live status";
        _sessionBadge.AccessibleDescription = "Shows whether PulseCast is ready, starting, live, reconnecting, or stopped.";

        var note = CreateLabel("Destination · Key · Go live", "muted", 9F, bold: false);
        note.Name = "chromeWorkflowHint";
        note.Dock = DockStyle.Fill;
        note.AutoSize = false;
        note.AutoEllipsis = true;
        note.TextAlign = ContentAlignment.MiddleCenter;
        note.Margin = new Padding(0);
        liveChrome.Controls.Add(_sessionBadge, 0, 0);
        liveChrome.Controls.Add(note, 0, 1);

        _themeButton.Text = "Use light theme";
        _themeButton.Tag = "secondary";
        _themeButton.Name = "themeButton";
        _themeButton.AccessibleName = "Switch color theme";
        _themeButton.AccessibleDescription = "Switch between dark and light appearance.";
        _themeButton.AutoSize = true;
        _themeButton.MinimumSize = new Size(150, 36);
        _themeButton.Anchor = AnchorStyles.Right | AnchorStyles.Top;
        _themeButton.Margin = new Padding(0, AppTheme.SpaceSm, 0, 0);
        _themeButton.TabIndex = 0;
        _themeButton.Click += (_, _) =>
        {
            _isLightTheme = !_isLightTheme;
            _themeButton.Text = _isLightTheme ? "Use dark theme" : "Use light theme";
            ApplyTheme();
        };

        header.Controls.Add(brand, 0, 0);
        header.Controls.Add(liveChrome, 1, 0);
        header.Controls.Add(_themeButton, 2, 0);
        return header;
    }

    private Control BuildPreviewCard()
    {
        var card = CreateCardPanel();
        card.Name = "mainPreviewCard";
        card.Margin = new Padding(0, 0, 0, AppTheme.SpaceMd);

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Tag = "surface"
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34F));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        var header = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 5,
            RowCount = 1,
            Margin = new Padding(0),
            Tag = "surface"
        };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 88F));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 62F));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 180F));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

        var sectionTitle = CreateLabel("Preview", "heading", 11F, bold: true);
        sectionTitle.Name = "previewSectionTitle";
        sectionTitle.Dock = DockStyle.Fill;
        sectionTitle.AutoSize = false;
        sectionTitle.TextAlign = ContentAlignment.MiddleLeft;
        sectionTitle.Margin = new Padding(0);
        sectionTitle.AccessibleName = "Preview";

        var layoutsTitle = CreateLabel("Layouts", "heading", 9F, bold: true);
        layoutsTitle.Name = "layoutsSectionTitle";
        layoutsTitle.Dock = DockStyle.Fill;
        layoutsTitle.AutoSize = false;
        layoutsTitle.TextAlign = ContentAlignment.MiddleLeft;
        layoutsTitle.Margin = new Padding(0);
        layoutsTitle.AccessibleName = "Layouts";

        _layoutBox = new ComboBox
        {
            Name = "layoutComboBox",
            Dock = DockStyle.Fill,
            DropDownStyle = ComboBoxStyle.DropDownList,
            FlatStyle = FlatStyle.Flat,
            Margin = new Padding(AppTheme.SpaceXs, 0, AppTheme.SpaceSm, 0),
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
            Margin = new Padding(AppTheme.SpaceSm, 0, AppTheme.SpaceSm, 0),
            Tag = "muted",
            AccessibleName = "Vertical canvas",
            AccessibleDescription =
                "Switch the large preview to the portrait canvas. Not Studio Mode."
        };
        _verticalToggle.CheckedChanged += OnVerticalToggleChanged;

        var availability = CreateLabel("What you see is what goes live", "muted", 9F, bold: false);
        availability.Name = "previewAvailabilityLabel";
        availability.Dock = DockStyle.Fill;
        availability.AutoSize = false;
        availability.TextAlign = ContentAlignment.MiddleRight;
        availability.Margin = new Padding(0);

        header.Controls.Add(sectionTitle, 0, 0);
        header.Controls.Add(layoutsTitle, 1, 0);
        header.Controls.Add(_layoutBox, 2, 0);
        header.Controls.Add(_verticalToggle, 3, 0);
        header.Controls.Add(availability, 4, 0);

        var previewStack = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            Margin = new Padding(0, 10, 0, 0),
            Tag = "surface"
        };
        previewStack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        previewStack.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        previewStack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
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
        _layoutHonestyLabel.AccessibleName = "Layout honesty";
        _layoutHonestyLabel.AccessibleDescription =
            "States which named layout is active and whether a UVC camera is bound by plain name or still waiting to be plugged in.";

        _verticalHonestyLabel = CreateLabel(string.Empty, "muted", 8F, bold: false);
        _verticalHonestyLabel.Name = "verticalCanvasHonestyLabel";
        _verticalHonestyLabel.Dock = DockStyle.Fill;
        _verticalHonestyLabel.AutoSize = true;
        _verticalHonestyLabel.Margin = new Padding(0, 4, 0, 0);
        _verticalHonestyLabel.Visible = false;

        _studioPreviewLabel = CreateLabel("Studio Preview: —", "muted", 8F, bold: false);
        _studioPreviewLabel.Name = "studioPreviewLabel";
        _studioPreviewLabel.AutoSize = true;
        _studioPreviewLabel.Visible = false;
        _studioProgramLabel = CreateLabel("Studio Program: —", "muted", 8F, bold: false);
        _studioProgramLabel.Name = "studioProgramLabel";
        _studioProgramLabel.AutoSize = true;
        _studioProgramLabel.Visible = false;
        var studioLooks = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            WrapContents = true,
            Margin = new Padding(0, 4, 0, 0),
            Tag = "surface"
        };
        studioLooks.Controls.Add(_studioPreviewLabel);
        studioLooks.Controls.Add(_studioProgramLabel);

        previewStack.Controls.Add(_previewSurface, 0, 0);
        previewStack.Controls.Add(_layoutHonestyLabel, 0, 1);
        previewStack.Controls.Add(_verticalHonestyLabel, 0, 2);
        previewStack.Controls.Add(studioLooks, 0, 3);

        layout.Controls.Add(header, 0, 0);
        layout.Controls.Add(previewStack, 0, 1);
        card.Controls.Add(layout);
        return card;
    }

    private void OnVerticalToggleChanged(object? sender, EventArgs e)
    {
        var on = _verticalToggle.Checked;
        _previewSurface.SetShowVertical(on);
        _layerInspector?.SetEditVertical(on);
        _verticalHonestyLabel.Visible = on;
        if (on)
        {
            _verticalHonestyLabel.Text =
                VerticalCanvas.DualDestinationHonesty + " " + VerticalCanvas.RecordingHonesty;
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

        if (_studioModeToggle is not null && _studioModeToggle.Checked)
        {
            _streamService.Studio.StagePreview("layout:" + entry.DisplayName);
            RefreshStudioLookLabels();
            return;
        }

        _streamService.Layouts.Apply(entry.Kind);
        RefreshLayoutHonestyLabel();
    }

    private void OnLayoutSessionChanged()
    {
        if (IsDisposed)
        {
            return;
        }

        if (IsHandleCreated && InvokeRequired)
        {
            BeginInvoke(RefreshLayoutHonestyLabel);
            return;
        }

        RefreshLayoutHonestyLabel();
    }

    private void RefreshLayoutHonestyLabel()
    {
        if (_layoutHonestyLabel is null)
        {
            return;
        }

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
            Margin = new Padding(0, 0, 0, AppTheme.SpaceMd),
            Tag = "background"
        };
        // Grouped rails under the preview: Output · Sources · Session (Go live).
        workspace.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42F));
        workspace.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30F));
        workspace.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 28F));
        workspace.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        var settings = BuildSettingsCard();
        settings.Margin = new Padding(0, 0, AppTheme.SpaceSm, 0);
        var layers = BuildLayersCard();
        layers.Margin = new Padding(AppTheme.SpaceSm, 0, AppTheme.SpaceSm, 0);
        var session = BuildSessionCard();
        session.Margin = new Padding(AppTheme.SpaceSm, 0, 0, 0);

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
        _layerInspector = new LayerInspectorPanel(_streamService.Layers, _streamService.Cameras, _streamService.Vertical)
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
        // Lower AutoSize rows overflow on short workspace heights; in-card scroll.
        card.AutoScroll = true;
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 44,
            Tag = "surface"
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58F));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42F));
        for (var row = 0; row < 44; row++)
        {
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        }

        var title = CreateLabel("Output", "heading", 11F, bold: true);
        title.Name = "outputSectionTitle";
        title.Margin = new Padding(0, 0, 0, AppTheme.SpaceSm);
        title.AccessibleName = "Output";
        layout.Controls.Add(title, 0, 0);
        layout.SetColumnSpan(title, 2);

        var platformLabel = CreateLabel("Destination", "muted", 8F, bold: true);
        platformLabel.Name = "destinationLabel";
        platformLabel.Margin = new Padding(0, 2, 0, 3);
        layout.Controls.Add(platformLabel, 0, 1);
        layout.SetColumnSpan(platformLabel, 2);

        _platformBox = new ComboBox
        {
            Name = "destinationComboBox",
            Dock = DockStyle.Fill,
            DropDownStyle = ComboBoxStyle.DropDownList,
            FlatStyle = FlatStyle.Flat,
            Margin = new Padding(0, 0, 0, 3),
            Tag = "input",
            AccessibleName = "Destination",
            AccessibleDescription = "Choose a platform or Record to this PC first. Protocol names stay secondary."
        };
        _platformBox.Items.AddRange(OutputDestination.All.Cast<object>().ToArray());
        _platformBox.SelectedItem = OutputDestination.LocalTest;
        _platformBox.SelectedIndexChanged += (_, _) => OnPlatformChanged();
        layout.Controls.Add(_platformBox, 0, 2);
        layout.SetColumnSpan(_platformBox, 2);

        _destinationHonestyLabel = CreateLabel(OutputDestination.NonRtmpReceiverHonesty, "muted", 8F, bold: false);
        _destinationHonestyLabel.Name = "destinationHonestyLabel";
        _destinationHonestyLabel.Margin = new Padding(0, 0, 0, 5);
        _destinationHonestyLabel.MaximumSize = new Size(420, 0);
        _destinationHonestyLabel.AutoSize = true;
        layout.Controls.Add(_destinationHonestyLabel, 0, 3);
        layout.SetColumnSpan(_destinationHonestyLabel, 2);

        _urlLabel = CreateLabel("Server URL", "muted", 8F, bold: true);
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
            TabIndex = 0,
            AccessibleName = "Server URL",
            AccessibleDescription = "Protocol URL for the chosen destination. Stream keys stay masked."
        };
        layout.Controls.Add(_urlBox, 0, 5);
        layout.SetColumnSpan(_urlBox, 2);

        _keyLabel = CreateLabel("Stream key", "muted", 8F, bold: true);
        _keyLabel.Name = "streamKeyLabel";
        _keyLabel.Margin = new Padding(0, 2, 0, 3);
        layout.Controls.Add(_keyLabel, 0, 6);
        layout.SetColumnSpan(_keyLabel, 2);

        _keyBox = new TextBox
        {
            Name = "streamKeyTextBox",
            UseSystemPasswordChar = true,
            Dock = DockStyle.Fill,
            Height = 30,
            BorderStyle = BorderStyle.FixedSingle,
            Margin = new Padding(0, 0, 0, 3),
            Tag = "input",
            TabIndex = 1,
            AccessibleName = "Stream key, masked",
            AccessibleDescription = "The stream key stays masked and is never shown in status text. It is saved only if Save key for reuse is on."
        };
        layout.Controls.Add(_keyBox, 0, 7);
        layout.SetColumnSpan(_keyBox, 2);

        _saveStreamKeyToggle = new CheckBox
        {
            Name = "saveStreamKeyCheckBox",
            Text = "Save key for reuse",
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 5),
            Tag = "surface",
            TabIndex = 2,
            AccessibleName = "Save key for reuse",
            AccessibleDescription =
                "Off by default. When on, PulseCast stores this stream key encrypted for the current Windows user and restores it next launch."
        };
        _saveStreamKeyToggle.CheckedChanged += (_, _) => OnSaveStreamKeyToggleChanged(StreamKeySlot.Primary);
        layout.Controls.Add(_saveStreamKeyToggle, 0, 8);
        layout.SetColumnSpan(_saveStreamKeyToggle, 2);

        _alsoSendToLabel = CreateLabel("Also send to", "muted", 8F, bold: true);
        _alsoSendToLabel.Name = "alsoSendToLabel";
        _alsoSendToLabel.Margin = new Padding(0, 8, 0, 3);
        _alsoSendToLabel.AutoSize = true;
        layout.Controls.Add(_alsoSendToLabel, 0, 9);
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
        layout.Controls.Add(_alsoSendToBox, 0, 10);
        layout.SetColumnSpan(_alsoSendToBox, 2);

        _alsoHonestyLabel = CreateLabel(DualOutput.ReceiverProofHonesty, "muted", 8F, bold: false);
        _alsoHonestyLabel.Name = "alsoSendToHonestyLabel";
        _alsoHonestyLabel.Margin = new Padding(0, 0, 0, 5);
        _alsoHonestyLabel.MaximumSize = new Size(420, 0);
        _alsoHonestyLabel.AutoSize = true;
        _alsoHonestyLabel.Visible = false;
        layout.Controls.Add(_alsoHonestyLabel, 0, 11);
        layout.SetColumnSpan(_alsoHonestyLabel, 2);

        _alsoUrlLabel = CreateLabel("Also server URL", "muted", 8F, bold: true);
        _alsoUrlLabel.Name = "alsoServerUrlLabel";
        _alsoUrlLabel.Margin = new Padding(0, 2, 0, 3);
        _alsoUrlLabel.AutoSize = true;
        _alsoUrlLabel.Visible = false;
        layout.Controls.Add(_alsoUrlLabel, 0, 12);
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
        layout.Controls.Add(_alsoUrlBox, 0, 13);
        layout.SetColumnSpan(_alsoUrlBox, 2);

        _alsoKeyLabel = CreateLabel("Also stream key", "muted", 8F, bold: true);
        _alsoKeyLabel.Name = "alsoStreamKeyLabel";
        _alsoKeyLabel.Margin = new Padding(0, 2, 0, 3);
        _alsoKeyLabel.AutoSize = true;
        _alsoKeyLabel.Visible = false;
        layout.Controls.Add(_alsoKeyLabel, 0, 14);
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
            AccessibleDescription = "Also-send-to stream key stays masked. It is saved only if Save key for reuse is on.",
            Visible = false
        };
        layout.Controls.Add(_alsoKeyBox, 0, 15);
        layout.SetColumnSpan(_alsoKeyBox, 2);

        _saveAlsoStreamKeyToggle = new CheckBox
        {
            Name = "saveAlsoStreamKeyCheckBox",
            Text = "Save key for reuse",
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 5),
            Tag = "surface",
            Visible = false,
            AccessibleName = "Save also-send-to key for reuse",
            AccessibleDescription =
                "Off by default. When on, PulseCast stores the second destination key encrypted for the current Windows user."
        };
        _saveAlsoStreamKeyToggle.CheckedChanged += (_, _) => OnSaveStreamKeyToggleChanged(StreamKeySlot.Also);
        layout.Controls.Add(_saveAlsoStreamKeyToggle, 0, 16);
        layout.SetColumnSpan(_saveAlsoStreamKeyToggle, 2);

        _primaryLaneStatusLabel = CreateLabel("Primary (Landscape): Stopped", "muted", 8F, bold: false);
        _primaryLaneStatusLabel.Name = "primaryLaneStatusLabel";
        _primaryLaneStatusLabel.Margin = new Padding(0, 2, 0, 2);
        _primaryLaneStatusLabel.AutoSize = true;
        _primaryLaneStatusLabel.MaximumSize = new Size(420, 0);
        layout.Controls.Add(_primaryLaneStatusLabel, 0, 17);
        layout.SetColumnSpan(_primaryLaneStatusLabel, 2);

        _alsoLaneStatusLabel = CreateLabel("Also send to (Vertical): Off", "muted", 8F, bold: false);
        _alsoLaneStatusLabel.Name = "alsoLaneStatusLabel";
        _alsoLaneStatusLabel.Margin = new Padding(0, 0, 0, 5);
        _alsoLaneStatusLabel.AutoSize = true;
        _alsoLaneStatusLabel.MaximumSize = new Size(420, 0);
        _alsoLaneStatusLabel.Visible = false;
        layout.Controls.Add(_alsoLaneStatusLabel, 0, 18);
        layout.SetColumnSpan(_alsoLaneStatusLabel, 2);

        _encoderLabel = CreateLabel("Encoder (advanced)", "muted", 8F, bold: true);
        _encoderLabel.Margin = new Padding(0, 2, 8, 3);
        var bitrateLabel = CreateLabel("Video quality (kbps)", "muted", 8F, bold: true);
        bitrateLabel.Margin = new Padding(0, 2, 0, 3);
        layout.Controls.Add(_encoderLabel, 0, 19);
        layout.Controls.Add(bitrateLabel, 1, 19);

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
            AccessibleDescription = "Auto prefers NVENC, then QSV, AMF, then x264."
        };
        // Full catalog until Shown probes FFmpeg and applies AdvertisedLabels. Default is Auto.
        _encoderBox.Items.AddRange(EncoderLabels.AllSelectable.Cast<object>().ToArray());
        _encoderBox.SelectedIndex = 0;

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
            AccessibleName = "Video quality bitrate in kilobits per second",
            AccessibleDescription = "Choose a bitrate from 500 through 50,000 kilobits per second."
        };
        layout.Controls.Add(_encoderBox, 0, 20);
        layout.Controls.Add(_bitrateBox, 1, 20);

        _inputLabel = CreateLabel("Input (advanced)", "muted", 8F, bold: true);
        _inputLabel.Margin = new Padding(0, 8, 0, 3);
        layout.Controls.Add(_inputLabel, 0, 21);
        layout.SetColumnSpan(_inputLabel, 2);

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
        _inputKindBox.Items.AddRange(new object[] { "Synthetic (lavfi)", "Your screen (Windows Capture)" });
        _inputKindBox.SelectedIndex = 1;
        _inputKindBox.SelectedIndexChanged += (_, _) => RefreshValidation();
        layout.Controls.Add(_inputKindBox, 0, 22);
        layout.SetColumnSpan(_inputKindBox, 2);

        _captureSourceLabel = CreateLabel("Your screen: (none)", "muted", 8F, bold: false);
        _captureSourceLabel.Margin = new Padding(0, 2, 0, 3);
        layout.Controls.Add(_captureSourceLabel, 0, 23);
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
        layout.Controls.Add(_pickSourceButton, 0, 24);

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
        layout.Controls.Add(_privacyOffButton, 1, 24);

        var audioBand = CreateLabel("Audio", "heading", 10F, bold: true);
        audioBand.Name = "audioSectionTitle";
        audioBand.Margin = new Padding(0, AppTheme.SpaceMd, 0, AppTheme.SpaceXs);
        audioBand.AccessibleName = "Audio";
        layout.Controls.Add(audioBand, 0, 25);
        layout.SetColumnSpan(audioBand, 2);

        var micLabel = CreateLabel("Your mic", "muted", 8F, bold: true);
        micLabel.Margin = new Padding(0, 2, 8, 3);
        var loopLabel = CreateLabel("Desktop audio", "muted", 8F, bold: true);
        loopLabel.Margin = new Padding(0, 2, 0, 3);
        layout.Controls.Add(micLabel, 0, 26);
        layout.Controls.Add(loopLabel, 1, 26);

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
        layout.Controls.Add(_micBox, 0, 27);
        layout.Controls.Add(_loopbackBox, 1, 27);

        _audioMixerStrip = new AudioMixerStripPanel(_streamService.Mixer)
        {
            Dock = DockStyle.Top,
            Margin = new Padding(0, 4, 0, 4)
        };
        layout.Controls.Add(_audioMixerStrip, 0, 28);
        layout.SetColumnSpan(_audioMixerStrip, 2);

        var cameraLabel = CreateLabel("Camera", "muted", 8F, bold: true);
        cameraLabel.Margin = new Padding(0, 8, 8, 3);
        var modeLabel = CreateLabel("Camera mode", "muted", 8F, bold: true);
        modeLabel.Margin = new Padding(0, 8, 0, 3);
        layout.Controls.Add(cameraLabel, 0, 29);
        layout.Controls.Add(modeLabel, 1, 29);

        _cameraBox = new ComboBox
        {
            Name = "cameraDeviceComboBox",
            Dock = DockStyle.Fill,
            DropDownStyle = ComboBoxStyle.DropDownList,
            FlatStyle = FlatStyle.Flat,
            Margin = new Padding(0, 0, 8, 0),
            Tag = "input",
            AccessibleName = "Camera",
            AccessibleDescription = "Pick a UVC webcam, phone, capture card, or virtual camera by plain name."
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
        _streamService.Cameras.Changed += OnCameraHubChanged;
        layout.Controls.Add(_cameraBox, 0, 30);
        layout.Controls.Add(_cameraModeBox, 1, 30);
        layout.Controls.Add(_cameraHonestyLabel, 0, 31);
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
                "Select a plugged-in or Windows-connected phone. Wi-Fi browser pairing is not wired yet."
        };
        _useMyPhoneButton.Click += (_, _) => OnUseMyPhoneClicked();
        layout.Controls.Add(_useMyPhoneButton, 0, 32);

        _phonePairingLabel = CreateLabel(
            SourceCatalog.PhoneWaitingHonesty,
            "muted",
            8F,
            bold: false);
        _phonePairingLabel.Name = "phonePairingLabel";
        _phonePairingLabel.Margin = new Padding(0, 10, 0, 0);
        _phonePairingLabel.MaximumSize = new Size(360, 0);
        layout.Controls.Add(_phonePairingLabel, 1, 32);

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
                "Start the local-network remote so a phone on the same Wi-Fi can control layouts, mute, privacy, replay, and Go live. Off until you tap this."
        };
        _pulseCastRemoteButton.Click += (_, _) => OnPulseCastRemoteClicked();
        layout.Controls.Add(_pulseCastRemoteButton, 0, 33);

        _remotePairingLabel = CreateLabel(
            PulseCastRemote.CombinedHonesty,
            "muted",
            8F,
            bold: false);
        _remotePairingLabel.Name = "remotePairingLabel";
        _remotePairingLabel.Margin = new Padding(0, 10, 0, 0);
        _remotePairingLabel.MaximumSize = new Size(360, 0);
        layout.Controls.Add(_remotePairingLabel, 1, 33);

        _recordToggle = new CheckBox
        {
            Name = "recordLocallyCheckBox",
            Text = "Save a copy (local recording)",
            AutoSize = true,
            Margin = new Padding(0, 8, 0, 3),
            Tag = "surface",
            AccessibleName = "Save a copy"
        };
        _recordToggle.CheckedChanged += (_, _) =>
        {
            if (_saveACopyToggle is not null && _saveACopyToggle.Checked != _recordToggle.Checked)
            {
                _saveACopyToggle.Checked = _recordToggle.Checked;
            }

            _recordPathBox.Enabled = _recordToggle.Checked
                || OutputDestination.IsRecordOnly(_platformBox.SelectedItem?.ToString());
            RefreshValidation();
        };
        layout.Controls.Add(_recordToggle, 0, 34);
        layout.SetColumnSpan(_recordToggle, 2);

        _recordPathLabel = CreateLabel("Recording path (advanced)", "muted", 8F, bold: true);
        _recordPathLabel.Margin = new Padding(0, 2, 0, 3);
        layout.Controls.Add(_recordPathLabel, 0, 35);
        layout.SetColumnSpan(_recordPathLabel, 2);

        _recordPathBox = new TextBox
        {
            Name = "localRecordingPathTextBox",
            Dock = DockStyle.Fill,
            Height = 30,
            BorderStyle = BorderStyle.FixedSingle,
            Margin = new Padding(0, 0, 0, 5),
            Tag = "input",
            Text = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
                "PulseCast",
                "recording.mp4"),
            AccessibleName = "Local recording path"
        };
        layout.Controls.Add(_recordPathBox, 0, 36);
        layout.SetColumnSpan(_recordPathBox, 2);

        _tlsVerifyToggle = new CheckBox
        {
            Name = "tlsVerifyCheckBox",
            Text = "Verify RTMPS certificates",
            Checked = true,
            AutoSize = true,
            Margin = new Padding(0, 4, 0, 3),
            Tag = "surface",
            AccessibleName = "Verify RTMPS certificates"
        };
        layout.Controls.Add(_tlsVerifyToggle, 0, 37);
        layout.SetColumnSpan(_tlsVerifyToggle, 2);

        _tlsCaLabel = CreateLabel("TLS CA file (optional)", "muted", 8F, bold: true);
        _tlsCaLabel.Margin = new Padding(0, 2, 0, 3);
        layout.Controls.Add(_tlsCaLabel, 0, 38);
        layout.SetColumnSpan(_tlsCaLabel, 2);

        _tlsCaBox = new TextBox
        {
            Name = "tlsCaFileTextBox",
            Dock = DockStyle.Fill,
            Height = 30,
            BorderStyle = BorderStyle.FixedSingle,
            Margin = new Padding(0, 0, 0, 5),
            Tag = "input",
            AccessibleName = "TLS CA file path"
        };
        layout.Controls.Add(_tlsCaBox, 0, 39);
        layout.SetColumnSpan(_tlsCaBox, 2);

        var advancedBand = CreateLabel("Advanced", "heading", 10F, bold: true);
        advancedBand.Name = "advancedSectionTitle";
        advancedBand.Margin = new Padding(0, AppTheme.SpaceMd, 0, AppTheme.SpaceXs);
        advancedBand.AccessibleName = "Advanced";
        layout.Controls.Add(advancedBand, 0, 40);
        layout.SetColumnSpan(advancedBand, 2);

        _advancedToggle = new CheckBox
        {
            Name = "advancedSettingsCheckBox",
            Text = "Advanced",
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 3),
            Tag = "surface",
            AccessibleName = "Show advanced settings"
        };
        _advancedToggle.CheckedChanged += (_, _) => ApplyAdvancedVisibility();
        layout.Controls.Add(_advancedToggle, 0, 41);

        _wgcStatusLabel = CreateLabel(WgcCapability.Describe(), "muted", 8F, bold: false);
        _wgcStatusLabel.Margin = new Padding(8, 4, 0, 0);
        layout.Controls.Add(_wgcStatusLabel, 1, 41);

        _settingsAdvancedPanel = BuildSettingsAdvancedPanel();
        _settingsAdvancedPanel.Visible = false;
        layout.Controls.Add(_settingsAdvancedPanel, 0, 42);
        layout.SetColumnSpan(_settingsAdvancedPanel, 2);

        _replayStudioHonestyLabel = CreateLabel(
            ReplayBuffer.SoakHonesty + " " + ReplayBuffer.MemoryCapHonesty + " "
            + VirtualCameraOutput.OsDriverHonesty + " "
            + VirtualCameraOutput.SoakHonesty + " " + StudioMode.DefaultWindowHonesty + " "
            + StudioMode.FadeHonesty + " " + StudioHotkeys.FocusHonesty,
            "muted",
            8F,
            bold: false);
        _replayStudioHonestyLabel.Name = "replayStudioHonestyLabel";
        _replayStudioHonestyLabel.Margin = new Padding(0, 4, 0, 0);
        _replayStudioHonestyLabel.MaximumSize = new Size(420, 0);
        _replayStudioHonestyLabel.AutoSize = true;
        _replayStudioHonestyLabel.Visible = false;
        layout.Controls.Add(_replayStudioHonestyLabel, 0, 43);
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
            RowCount = 10,
            Tag = "surface"
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58F));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42F));
        for (var row = 0; row < 10; row++)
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
            AccessibleDescription =
                "Enable the in-process virtual camera slot. OS driver install and other-app pickup are not claimed yet. Off until enabled."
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
            AccessibleDescription = "Cut is applied on Take. Fade is listed, but timed blend is deferred."
        };
        _studioTransitionBox.Items.AddRange(new object[] { "Cut", "Fade" });
        _studioTransitionBox.SelectedIndex = 0;
        layout.Controls.Add(_studioModeToggle, 0, 2);
        layout.Controls.Add(_studioTransitionBox, 1, 2);

        var hotkeyLabel = CreateLabel("Hotkeys", "muted", 8F, bold: true);
        hotkeyLabel.Margin = new Padding(0, 8, 0, 3);
        layout.Controls.Add(hotkeyLabel, 0, 3);
        layout.SetColumnSpan(hotkeyLabel, 2);

        _hotkeyGoLiveBox = CreateHotkeyBox("hotkeyGoLiveTextBox", "Go live hotkey", "F9");
        _hotkeyStopBox = CreateHotkeyBox("hotkeyStopTextBox", "Stop hotkey", "F10");
        _hotkeyMuteBox = CreateHotkeyBox("hotkeyMuteTextBox", "Mute hotkey", "F8");
        _hotkeyLayoutBox = CreateHotkeyBox("hotkeyLayoutSwitchTextBox", "Layout switch hotkey", "F7");
        _hotkeySaveReplayBox = CreateHotkeyBox("hotkeySaveReplayTextBox", "Save replay hotkey", "F11");
        _hotkeyTakeBox = CreateHotkeyBox("hotkeyTakeTextBox", "Take hotkey", "F6");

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

        var saveReplayHotkeyLabel = CreateLabel("Save replay", "muted", 8F, bold: false);
        var takeHotkeyLabel = CreateLabel("Take", "muted", 8F, bold: false);
        layout.Controls.Add(saveReplayHotkeyLabel, 0, 8);
        layout.Controls.Add(_hotkeySaveReplayBox, 1, 8);
        layout.Controls.Add(takeHotkeyLabel, 0, 9);
        layout.Controls.Add(_hotkeyTakeBox, 1, 9);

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

        _replaySecondsBox.Enabled = _replayBufferToggle.Checked && _replayBufferToggle.Enabled;
        ApplySaveReplayButtonState();
    }

    private void ApplySaveReplayButtonState()
    {
        if (_saveReplayButton is null || _replayBufferToggle is null)
        {
            return;
        }

        _saveReplayButton.Enabled = _replayBufferToggle.Checked && !_replaySaveInFlight;
    }

    private void ApplyStudioModeUiState()
    {
        if (_studioTransitionBox is null)
        {
            return;
        }

        _studioTransitionBox.Enabled = _studioModeToggle.Checked;
        if (_studioTakeButton is not null)
        {
            _studioTakeButton.Visible = _studioModeToggle.Checked;
        }

        if (_studioPreviewLabel is not null)
        {
            _studioPreviewLabel.Visible = _studioModeToggle.Checked;
            _studioProgramLabel.Visible = _studioModeToggle.Checked;
        }

        if (_studioModeToggle.Checked)
        {
            _streamService.Studio.Enable();
            _streamService.Studio.Transition = StudioMode.ParseTransition(_studioTransitionBox.SelectedItem?.ToString());
            if (_layoutBox?.SelectedItem is NamedLayoutCatalog.Entry entry)
            {
                _streamService.Studio.StagePreview("layout:" + entry.DisplayName);
            }
        }
        else
        {
            _streamService.Studio.Disable();
        }

        RefreshStudioLookLabels();
    }

    private void RefreshStudioLookLabels()
    {
        if (_studioPreviewLabel is null)
        {
            return;
        }

        _studioPreviewLabel.Text = "Studio Preview: " + (_streamService.Studio.PreviewLook ?? "—");
        _studioProgramLabel.Text = "Studio Program: " + (_streamService.Studio.ProgramLook ?? "—");
    }

    private void OnCameraHubChanged()
    {
        if (IsDisposed)
        {
            return;
        }

        if (IsHandleCreated && InvokeRequired)
        {
            BeginInvoke(RefreshCameraAndPhoneUi);
            return;
        }

        if (!IsHandleCreated && _streamService.Cameras.ProbesModesInBackground)
        {
            // Background mode probes can finish during construction; OnShown catches up.
            return;
        }

        RefreshCameraAndPhoneUi();
    }

    private void RefreshCameraAndPhoneUi()
    {
        PopulateCameraDevices();
        RefreshPhoneLayerBindings();
        RefreshPhonePairingHonesty();
    }

    private void PopulateCameraDevices()
    {
        _suppressCameraUi = true;
        try
        {
            var previousItem = _cameraBox.SelectedItem as CameraDeviceItem;
            var previousWasNone = previousItem is not null && string.IsNullOrEmpty(previousItem.Id);
            var previousId = previousItem?.Id;
            _cameraBox.Items.Clear();
            _cameraBox.Items.Add(new CameraDeviceItem(null, "(none — plug in a UVC device)"));
            var deviceIds = new List<string>();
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
                deviceIds.Add(device.Id);
            }

            _cameraBox.SelectedIndex = CameraPickerSelection.DeviceIndexAfterRefresh(
                previousWasNone,
                previousId,
                deviceIds);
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

        var remembered = _streamService.Layouts.ResolvePreferredMode(device)?.IdentityKey;
        _cameraModeBox.SelectedIndex = CameraPickerSelection.ModeIndexAfterRefresh(device.Modes, remembered);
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
        _streamService.Layouts.CameraExplicitlyUnbound = device is null;
        if (device is null)
        {
            _phoneLayersExplicitlyUnbound = true;
        }
        else if (device.Kind == CameraDeviceKind.Phone)
        {
            _phoneLayersExplicitlyUnbound = false;
        }

        _streamService.Layouts.PreferredWebcamId =
            device?.Kind == CameraDeviceKind.Webcam ? device.Id : null;

        if (device is not null && modeItem?.Mode is not null)
        {
            _streamService.Layouts.RememberCameraMode(device.Id, modeItem.Mode.IdentityKey);
        }

        CameraLayerBinder.ApplyPickerSelection(
            _streamService.Layers,
            device,
            modeItem?.Mode);

        if (_streamService.Layouts.Current is NamedLayoutKind.ScreenAndCamera or NamedLayoutKind.Camera)
        {
            _streamService.Layouts.Apply(_streamService.Layouts.Current);
            // Re-apply preferred device/mode after layout bind.
            if (device is not null)
            {
                CameraLayerBinder.ApplyPickerSelection(
                    _streamService.Layers,
                    device,
                    modeItem?.Mode);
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
                + " Plug in a UVC webcam, phone, or capture card — it appears by plain name. "
                + CameraDeviceInfo.VendorNonUvcHonesty;
            return;
        }

        var mode = (_cameraModeBox.SelectedItem as CameraModeItem)?.Mode;
        var vendor = device.IsUvcClassCompliant
            ? string.Empty
            : " " + (string.IsNullOrWhiteSpace(device.VendorHonestyNote)
                ? CameraDeviceInfo.VendorNonUvcHonesty
                : device.VendorHonestyNote);
        var live = _streamService.Layers.Layers.Any(layer =>
            string.Equals(layer.BoundDeviceId, device.Id, StringComparison.Ordinal)
            && layer.HasLiveCapture);
        if (!live || device.Modes.Count == 0 || mode is null)
        {
            _cameraHonestyLabel.Text =
                $"{device.PlainName} — listed by plain name; {PreviewLayer.PreviewCaptureInactiveHonesty} (placeholder).{vendor}";
            return;
        }

        _cameraHonestyLabel.Text = $"{device.PlainName} — {mode.DisplayLabel}.{vendor}";
    }

    private void OnUseMyPhoneClicked()
    {
        var result = PhoneUseMyPhoneFlow.Resolve(_streamService.Cameras, pairing: null);

        if (result.Outcome == PhoneUseMyPhoneOutcome.SelectedExistingDevice && result.Device is not null)
        {
            _phoneLayersExplicitlyUnbound = false;
            SelectCameraDevice(result.Device.Id);
            EnsurePhoneLayerBound(result.Device);
            var live = PhoneLayerHasLiveCapture(result.Device.Id);
            _phonePairingLabel.Text = live
                ? $"{result.Device.PlainName} selected — USB webcam or Windows connected camera. "
                  + "PulseCast Remote is a separate opt-in control page."
                : $"{result.Device.PlainName} selected — listed by plain name; "
                  + $"{PreviewLayer.PreviewCaptureInactiveHonesty} (placeholder). "
                  + "PulseCast Remote is a separate opt-in control page.";
            _activityLabel.Text = live
                ? $"Use my phone — {result.Device.PlainName}."
                : $"Use my phone — {result.Device.PlainName} (placeholder; {PreviewLayer.PreviewCaptureInactiveHonesty}).";
            return;
        }

        _phonePairingLabel.Text = SourceCatalog.PhoneBrowserPairingNotWiredHonesty;
        _activityLabel.Text = SourceCatalog.PhoneBrowserPairingNotWiredHonesty;
    }

    private void OnPulseCastRemoteClicked()
    {
        if (_lanServer is { IsRunning: true })
        {
            StopLanRemote();
            _remotePairingLabel.Text = PulseCastRemote.CombinedHonesty + " Remote is off.";
            _activityLabel.Text = "PulseCast Remote stopped.";
            _pulseCastRemoteButton.Text = "PulseCast Remote";
            return;
        }

        EnsureLocalControlSurface();
        var host = TryGetLanIPv4() ?? "127.0.0.1";
        _phonePairing = PhonePairingSession.Start(host, port: LocalLanHttpServer.DefaultPort);
        EnsureLanRouter(_phonePairing);
        try
        {
            _lanServer ??= new LocalLanHttpServer();
            // Bind all interfaces so a phone on the same Wi-Fi can reach the LAN URL.
            // Host-header checks still reject unexpected names.
            _lanServer.Start(_lanRouter!, "0.0.0.0", LocalLanHttpServer.DefaultPort);
        }
        catch (Exception ex)
        {
            StopLanRemote();
            _remotePairingLabel.Text =
                "Could not start the local remote listener. "
                + DiagnosticRedactor.RedactException(ex, _phonePairing?.PairingCode);
            _activityLabel.Text = "PulseCast Remote did not start.";
            return;
        }

        _pulseCastRemoteButton.Text = "Stop remote";
        _remotePairingLabel.Text =
            $"Code {_phonePairing.PairingCode} — open {_phonePairing.RemoteUrl}. "
            + "Layouts, mute, privacy, replay, Take, and Go live from the phone. "
            + "Local HTTP on this Wi-Fi; trusted HTTPS soak is deferred. "
            + PulseCastRemote.CombinedHonesty;
        _activityLabel.Text =
            "PulseCast Remote started — same Wi-Fi pairing as Use my phone. Local network only.";
    }

    private void EnsureLanRouter(PhonePairingSession pairing)
    {
        EnsureLocalControlSurface();
        if (_localControl is null)
        {
            return;
        }

        var layoutLabels = NamedLayoutCatalog.Entries.Select(e => e.DisplayName).ToArray();
        var hosts = new List<string> { "127.0.0.1", "localhost", pairingHost(pairing) };
        _remoteDispatcher?.Detach();
        IUiThreadDispatcher dispatcher = new UiThreadDispatcher(this);
        _remoteDispatcher = dispatcher;
        _lanRouter = new LocalLanControlRouter(
            pairing,
            _localControl,
            phonePageHtml: PhoneWebAppPage.RenderHtml(new PhoneWebAppPageModel(
                pairing.PairingCode,
                new[] { "720p", "1080p", "Best the phone reports" })),
            remotePageHtml: RemoteControlPage.RenderHtml(new RemoteControlPageModel(
                pairing.PairingCode,
                layoutLabels)),
            allowedHosts: hosts,
            dispatch: work => dispatcher.Invoke(work));

        static string pairingHost(PhonePairingSession session)
        {
            try
            {
                return new Uri(session.RemoteUrl).Host;
            }
            catch (UriFormatException)
            {
                return "127.0.0.1";
            }
        }
    }

    private void StopLanRemote()
    {
        _remoteDispatcher?.Detach();
        _remoteDispatcher = null;
        try { _lanServer?.Stop(); } catch { /* ignore */ }
        _phonePairing?.Revoke();
        _lanRouter = null;
        if (_pulseCastRemoteButton is not null)
        {
            _pulseCastRemoteButton.Text = "PulseCast Remote";
        }
    }

    /// <summary>Test hook for the LAN remote router built from the current pairing session.</summary>
    internal LocalLanControlRouter? LanRouterForTests => _lanRouter;

    /// <summary>Test hook for the dispatcher that moves remote requests onto the UI thread.</summary>
    internal UiThreadDispatcher? RemoteDispatcherForTests => (UiThreadDispatcher?)_remoteDispatcher;

    /// <summary>Test hook to set a plain-words 1.6-style load warning for remote status.</summary>
    internal void SetLoadWarningForTests(string? plain) => _loadWarning.PlainText = plain;

    /// <summary>Test hook for the reusable local control surface.</summary>
    internal ILocalControlSurface? LocalControlForTests => _localControl;

    /// <summary>Test hook for the opt-in LAN listener. Null until PulseCast Remote is started.</summary>
    internal LocalLanHttpServer? LanServerForTests => _lanServer;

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
        CameraLayerBinder.BindListedDevice(
            layer,
            device,
            device.Modes.Count == 0 ? null : CameraCaptureMode.AutoPick(device.Modes));

        _streamService.Layers.SetVisible(layer.Id, true);
        _streamService.Layers.Select(layer.Id);
        _streamService.Layers.NotifyMutated();
    }

    private void RefreshPhoneLayerBindings()
    {
        PhoneLayerBinding.Refresh(
            _streamService.Layers,
            _streamService.Cameras,
            _phoneLayersExplicitlyUnbound);
    }

    private void RefreshPhonePairingHonesty()
    {
        if (_phonePairingLabel is null)
        {
            return;
        }

        var phoneLayer = _streamService.Layers.Layers.FirstOrDefault(l => l.Kind == PreviewLayerKind.PhoneStub);
        if (phoneLayer is { IsBoundToDevice: true })
        {
            _phonePairingLabel.Text = phoneLayer.HasLiveCapture
                ? phoneLayer.HonestyNote
                : $"{phoneLayer.DisplayName} — listed by plain name; {PreviewLayer.PreviewCaptureInactiveHonesty} (placeholder).";
            return;
        }

        _phonePairingLabel.Text = SourceCatalog.PhoneWaitingHonesty;
    }

    private bool PhoneLayerHasLiveCapture(string deviceId) =>
        _streamService.Layers.Layers.Any(layer =>
            layer.Kind == PreviewLayerKind.PhoneStub
            && string.Equals(layer.BoundDeviceId, deviceId, StringComparison.Ordinal)
            && layer.HasLiveCapture);

    private void OnPlatformChanged()
    {
        if (_suppressPlatformUrlWrite)
        {
            return;
        }

        var destination = _platformBox.SelectedItem?.ToString() ?? OutputDestination.LocalTest;
        var suggested = OutputDestination.SuggestedServerUrl(destination);
        if (!string.IsNullOrWhiteSpace(suggested))
        {
            _urlBox.Text = suggested;
        }

        if (OutputDestination.IsRecordOnly(destination))
        {
            _recordToggle.Checked = true;
            if (_saveACopyToggle is not null)
            {
                _saveACopyToggle.Checked = true;
            }
        }

        ApplyDestinationUiState();
        RefreshValidation();
    }

    private void ApplyDestinationUiState()
    {
        var destination = _platformBox.SelectedItem?.ToString() ?? OutputDestination.LocalTest;
        var recordOnly = OutputDestination.IsRecordOnly(destination);
        var protocol = OutputDestination.ResolveProtocol(destination);
        var protocolLabel = OutputDestination.ProtocolLabel(destination);
        var editing = _platformBox.Enabled;
        _urlLabel.Text = recordOnly
            ? "Server URL (not used)"
            : $"Server URL · {protocolLabel}";
        _urlBox.Enabled = editing && !recordOnly;
        _keyBox.Enabled = editing && !recordOnly;
        _destinationHonestyLabel.Visible = protocol is OutputProtocol.Srt or OutputProtocol.Whip;
        if (recordOnly)
        {
            _recordToggle.Checked = true;
            if (_saveACopyToggle is not null)
            {
                _saveACopyToggle.Checked = true;
            }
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
        var editing = _platformBox.Enabled;
        _alsoHonestyLabel.Visible = enabled;
        _alsoUrlLabel.Visible = enabled;
        _alsoUrlBox.Visible = enabled;
        _alsoKeyLabel.Visible = enabled;
        _alsoKeyBox.Visible = enabled;
        _saveAlsoStreamKeyToggle.Visible = enabled;
        _alsoLaneStatusLabel.Visible = enabled;
        _alsoUrlBox.Enabled = editing && enabled;
        _alsoKeyBox.Enabled = editing && enabled;
        _saveAlsoStreamKeyToggle.Enabled = editing && enabled;
        if (enabled)
        {
            var protocol = OutputDestination.ProtocolLabel(also);
            _alsoUrlLabel.Text = $"Also server URL · {protocol}";
        }

        UpdateStreamKeyLabels();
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

    private void ApplyAdvancedVisibility()
    {
        var advanced = _advancedToggle.Checked;
        var destination = _platformBox.SelectedItem?.ToString() ?? OutputDestination.LocalTest;
        var needsUrl = destination is OutputDestination.CustomRtmp
            or OutputDestination.CustomSrt
            or OutputDestination.CustomWhip;
        foreach (var control in new Control[]
                 {
                     _encoderLabel, _encoderBox, _inputLabel, _inputKindBox,
                     _recordPathLabel, _recordPathBox, _tlsVerifyToggle, _tlsCaLabel, _tlsCaBox,
                     _wgcStatusLabel, _settingsAdvancedPanel, _replayStudioHonestyLabel
                 })
        {
            control.Visible = advanced;
        }

        // Custom / SRT / WHIP need the URL even in Basic; named platforms keep URL behind Advanced.
        _urlLabel.Visible = advanced || needsUrl;
        _urlBox.Visible = advanced || needsUrl;

        ApplyDestinationUiState();
        // Destination already sets URL; Basic still needs the key + video quality + screen/mic.
        EnsurePickButtonVisibleInSettingsCard();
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
            _captureSourceLabel.Text = "Your screen: unsupported";
            RefreshValidation();
            return;
        }

        var (selection, item) = await WgcSourcePicker.PickItemAsync(Handle).ConfigureAwait(true);
        switch (selection.Outcome)
        {
            case CaptureSelectionOutcome.Selected when item is not null:
                _selectedCaptureItem = item;
                _selectedCaptureName = selection.DisplayName;
                _captureSourceLabel.Text = "Your screen: " + selection.DisplayName;
                _activityLabel.Text = selection.Detail ?? "Source selected.";
                break;
            case CaptureSelectionOutcome.Canceled:
                _activityLabel.Text = selection.Detail ?? "Picker canceled.";
                break;
            case CaptureSelectionOutcome.Denied:
                _selectedCaptureItem = null;
                _selectedCaptureName = null;
                _captureSourceLabel.Text = "Your screen: denied";
                _activityLabel.Text = selection.Detail ?? "Capture access denied.";
                break;
            default:
                _selectedCaptureItem = null;
                _selectedCaptureName = null;
                _captureSourceLabel.Text = "Your screen: unsupported";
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
        // Short workspace column under the preview — AutoScroll keeps Go live reachable.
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

        var title = CreateLabel("Session", "heading", 11F, bold: true);
        title.Name = "sessionSectionTitle";
        title.Margin = new Padding(0, 0, 0, AppTheme.SpaceXs);
        title.AccessibleName = "Session";
        layout.Controls.Add(title, 0, 0);

        _sessionStatus.Text = "Ready — enter a stream key, pick your screen, then Go live.";
        _sessionStatus.Name = "sessionStatusLabel";
        _sessionStatus.Dock = DockStyle.Top;
        _sessionStatus.AutoSize = false;
        _sessionStatus.Height = 36;
        _sessionStatus.TextAlign = ContentAlignment.MiddleLeft;
        _sessionStatus.Margin = new Padding(0, 0, 0, AppTheme.SpaceXs);
        _sessionStatus.AccessibleName = "Session status";
        _sessionStatus.AccessibleDescription = "Shows lifecycle state without echoing destinations or stream keys.";
        layout.Controls.Add(_sessionStatus, 0, 1);

        _healthStatus.Text = string.Empty;
        _healthStatus.Name = "healthStatusLabel";
        _healthStatus.AutoSize = true;
        _healthStatus.UseMnemonic = false;
        _healthStatus.TabStop = false;
        _healthStatus.Tag = "accent";
        _healthStatus.Font = GetCachedFont(8F, bold: true);
        _healthStatus.Margin = new Padding(0, 0, 0, AppTheme.SpaceXs);
        _healthStatus.AccessibleName = "Stream health";
        _healthStatus.AccessibleDescription = "Plain-words overload or dropped-frame warning while live.";
        layout.Controls.Add(_healthStatus, 0, 2);

        var buttons = new FlowLayoutPanel
        {
            Name = "sessionActionRow",
            Dock = DockStyle.Top,
            AutoSize = true,
            WrapContents = true,
            FlowDirection = FlowDirection.LeftToRight,
            Margin = new Padding(0, AppTheme.SpaceXs, 0, AppTheme.SpaceXs),
            Padding = new Padding(0),
            Tag = "surface"
        };

        _startButton.Text = "Go live";
        _startButton.Name = "startStreamButton";
        _startButton.Tag = "primary";
        _startButton.AutoSize = true;
        _startButton.Font = GetCachedFont(10F, bold: true);
        _startButton.MinimumSize = AppTheme.PrimaryButtonMinSize;
        _startButton.Margin = new Padding(0, 0, AppTheme.SpaceSm, AppTheme.SpaceXs);
        _startButton.TabIndex = 0;
        _startButton.AccessibleName = "Go live";
        _startButton.AccessibleDescription = "Validates inputs and starts publishing or local recording. Stream keys stay masked.";
        _startButton.Click += async (_, _) => await StartStreamAsync();

        _saveACopyToggle = new CheckBox
        {
            Name = "saveACopyCheckBox",
            Text = "Save a copy",
            AutoSize = true,
            Margin = new Padding(0, 10, AppTheme.SpaceSm, AppTheme.SpaceXs),
            Tag = "surface",
            TabIndex = 2,
            AccessibleName = "Save a copy",
            AccessibleDescription = "Also write a local MP4 beside Go live, or record-only when destination is Record to this PC."
        };
        _saveACopyToggle.CheckedChanged += (_, _) =>
        {
            if (OutputDestination.IsRecordOnly(_platformBox.SelectedItem?.ToString()) && !_saveACopyToggle.Checked)
            {
                _saveACopyToggle.Checked = true;
                return;
            }

            if (_recordToggle is not null && _recordToggle.Checked != _saveACopyToggle.Checked)
            {
                _recordToggle.Checked = _saveACopyToggle.Checked;
            }

            RefreshValidation();
        };

        _stopButton.Text = "Stop";
        _stopButton.Name = "stopStreamButton";
        _stopButton.Tag = "danger";
        _stopButton.AutoSize = true;
        _stopButton.Font = GetCachedFont(10F, bold: true);
        _stopButton.MinimumSize = AppTheme.DangerButtonMinSize;
        _stopButton.Enabled = false;
        _stopButton.Margin = new Padding(0, 0, AppTheme.SpaceSm, AppTheme.SpaceXs);
        _stopButton.TabIndex = 1;
        _stopButton.AccessibleName = "Stop stream";
        _stopButton.AccessibleDescription = "Stops the stream service. Stop is idempotent.";
        _stopButton.Click += async (_, _) => await StopStreamAsync();

        _stepDownButton.Text = "Lower video quality";
        _stepDownButton.Name = "stepDownVideoQualityButton";
        _stepDownButton.Tag = "secondary";
        _stepDownButton.AutoSize = true;
        _stepDownButton.MinimumSize = AppTheme.SecondaryButtonMinSize;
        _stepDownButton.Enabled = false;
        _stepDownButton.Visible = false;
        _stepDownButton.Margin = new Padding(0, 0, 0, AppTheme.SpaceXs);
        _stepDownButton.TabIndex = 5;
        _stepDownButton.AccessibleName = "Lower video quality";
        _stepDownButton.AccessibleDescription =
            "One-click step down of Video quality after an overload warning. Never changes quality silently.";
        _stepDownButton.Click += (_, _) => ApplyStepDownFromUi();

        _saveReplayButton = new Button
        {
            Text = "Save Replay",
            Name = "saveReplayButton",
            Tag = "secondary",
            AutoSize = true,
            MinimumSize = AppTheme.SecondaryButtonMinSize,
            Margin = new Padding(0, 0, AppTheme.SpaceSm, AppTheme.SpaceXs),
            TabIndex = 3,
            AccessibleName = "Save Replay",
            AccessibleDescription = "Save the current replay buffer as a playable MP4."
        };
        _saveReplayButton.Click += (_, _) => ExecuteSaveReplay();

        _studioTakeButton = new Button
        {
            Text = "Take",
            Name = "studioTakeButton",
            Tag = "secondary",
            AutoSize = true,
            MinimumSize = AppTheme.SecondaryButtonMinSize,
            Margin = new Padding(0, 0, AppTheme.SpaceSm, AppTheme.SpaceXs),
            TabIndex = 4,
            Visible = false,
            AccessibleName = "Take",
            AccessibleDescription = "Take the staged studio preview to program with a cut."
        };
        _studioTakeButton.Click += (_, _) => ExecuteStudioTake();

        // Hierarchy: primary Go live + Stop first; Save a copy stays in the same parent for layout tests.
        buttons.Controls.Add(_startButton);
        buttons.Controls.Add(_stopButton);
        buttons.Controls.Add(_saveACopyToggle);
        buttons.Controls.Add(_saveReplayButton);
        buttons.Controls.Add(_studioTakeButton);
        buttons.Controls.Add(_stepDownButton);
        layout.Controls.Add(buttons, 0, 3);

        _footerLabel.Text = "Preferences are saved. Stream keys stay off disk unless Save key for reuse is on.";
        _footerLabel.AutoSize = true;
        _footerLabel.Dock = DockStyle.Top;
        _footerLabel.MaximumSize = new Size(240, 0);
        _footerLabel.UseMnemonic = false;
        _footerLabel.TabStop = false;
        _footerLabel.Tag = "muted";
        _footerLabel.Font = GetCachedFont(8F, bold: false);
        _footerLabel.Margin = new Padding(0, AppTheme.SpaceXs, 0, 0);
        layout.Controls.Add(_footerLabel, 0, 4);

        card.Controls.Add(layout);
        return card;
    }

    private Control BuildActivityCard()
    {
        var card = CreateCardPanel();
        card.Name = "activityCard";
        card.Padding = AppTheme.ActivityPadding;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Tag = "surface"
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 78F));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        var title = CreateLabel("Activity", "heading", 9F, bold: true);
        title.Name = "activitySectionTitle";
        title.Dock = DockStyle.Fill;
        title.AutoSize = false;
        title.TextAlign = ContentAlignment.MiddleLeft;
        title.Margin = new Padding(0, 0, AppTheme.SpaceSm, 0);
        title.AccessibleName = "Activity";

        _activityLabel.Text = "No activity yet.";
        _activityLabel.Name = "activityLabel";
        _activityLabel.Dock = DockStyle.Fill;
        _activityLabel.AutoSize = false;
        _activityLabel.TextAlign = ContentAlignment.MiddleLeft;
        _activityLabel.Margin = new Padding(0);
        _activityLabel.Tag = "muted";
        _activityLabel.Font = GetCachedFont(9F, bold: false);
        _activityLabel.AccessibleName = "Activity area";

        layout.Controls.Add(title, 0, 0);
        layout.Controls.Add(_activityLabel, 1, 0);
        card.Controls.Add(layout);
        return card;
    }

    private void LoadPreferencesIntoUi()
    {
        if (!ConfigurationService.TryLoad(out var preferences))
        {
            preferences = new StreamPreferences();
            // Corrupt/unreadable prefs must not turn reuse off and wipe DPAPI blobs.
            // Infer reuse from existing ciphertext; restore when possible.
            InferSaveKeyFlagsFromStoredBlobs(preferences);
            _activityLabel.Text =
                "Could not read preferences; using defaults. Saved stream keys were kept.";
            ApplyLoadedPreferencesToUi(
                preferences,
                restoreStreamKeys: true,
                priorNotice: "Could not read preferences; using defaults.");
            return;
        }

        ApplyLoadedPreferencesToUi(preferences, restoreStreamKeys: true);
    }

    /// <summary>
    /// When <c>pulsecast.json</c> cannot be read, keep encrypted keys unless the user
    /// later clears them or turns reuse off after preferences become writable again.
    /// </summary>
    private static void InferSaveKeyFlagsFromStoredBlobs(StreamPreferences preferences)
    {
        if (StreamKeyStore.MayExist(StreamKeySlot.Primary))
        {
            preferences.SaveKeyForReuse = true;
        }

        if (StreamKeyStore.MayExist(StreamKeySlot.Also))
        {
            preferences.SaveAlsoKeyForReuse = true;
        }
    }

    private void ApplyLoadedPreferencesToUi(StreamPreferences preferences, bool restoreStreamKeys, string? priorNotice = null)
    {
        _urlBox.Text = string.IsNullOrWhiteSpace(preferences.ServerUrl)
            ? "rtmp://localhost/live"
            : preferences.ServerUrl;

        _suppressPlatformUrlWrite = true;
        try
        {
            var destination = string.IsNullOrWhiteSpace(preferences.Destination)
                ? OutputDestination.FromPlatform(preferences.Platform, preferences.ServerUrl)
                : preferences.Destination;
            var destinationIndex = _platformBox.Items.IndexOf(destination);
            _platformBox.SelectedIndex = destinationIndex >= 0
                ? destinationIndex
                : _platformBox.Items.IndexOf(OutputDestination.LocalTest);
        }
        finally
        {
            _suppressPlatformUrlWrite = false;
        }

        // Blank/unknown saved encoder → x264, NOT Auto. Explicit Auto is preserved.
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

        _advancedToggle.Checked = preferences.AdvancedSettingsVisible;
        _recordToggle.Checked = preferences.RecordLocally
            || OutputDestination.IsRecordOnly(_platformBox.SelectedItem?.ToString());
        _saveACopyToggle.Checked = _recordToggle.Checked;
        if (!string.IsNullOrWhiteSpace(preferences.LocalRecordingPath))
        {
            _recordPathBox.Text = preferences.LocalRecordingPath;
        }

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
        _hotkeySaveReplayBox.Text = string.IsNullOrWhiteSpace(preferences.HotkeySaveReplay)
            ? "F11"
            : preferences.HotkeySaveReplay;
        _hotkeyTakeBox.Text = string.IsNullOrWhiteSpace(preferences.HotkeyTake)
            ? "F6"
            : preferences.HotkeyTake;

        ApplyDestinationUiState();
        ApplyAlsoSendToUiState();
        ApplyReplayBufferUiState();
        ApplyStudioModeUiState();
        RebuildHotkeyDispatcher();
        SyncReplayAndVirtualCameraServices();

        _tlsVerifyToggle.Checked = preferences.TlsVerify;
        _tlsCaBox.Text = preferences.TlsCaFilePath ?? string.Empty;

        if (restoreStreamKeys)
        {
            var restoreNotice = RestoreSavedStreamKeys(preferences);
            if (restoreNotice is not null)
            {
                restoreNotice = JoinNotices(priorNotice, restoreNotice);
            }

            if (!string.IsNullOrEmpty(restoreNotice))
            {
                _activityLabel.Text = restoreNotice;
            }
            else if (preferences.LastSavedUtc is { } saved)
            {
                _activityLabel.Text = $"Loaded preferences (saved {saved.ToLocalTime():yyyy-MM-dd HH:mm}).";
            }
        }
    }

    private string? RestoreSavedStreamKeys(StreamPreferences preferences)
    {
        string? restoreNotice = null;
        _suppressStreamKeyPersist = true;
        try
        {
            _saveStreamKeyToggle.Checked = preferences.SaveKeyForReuse;
            _saveAlsoStreamKeyToggle.Checked = preferences.SaveAlsoKeyForReuse;
            UpdateStreamKeyLabels();

            if (preferences.SaveKeyForReuse)
            {
                restoreNotice = RestoreSavedStreamKey(StreamKeySlot.Primary, _keyBox);
            }
            else if (!StreamKeyStore.Delete(StreamKeySlot.Primary))
            {
                restoreNotice ??= "Could not clear the saved stream key.";
            }

            if (preferences.SaveAlsoKeyForReuse)
            {
                restoreNotice = JoinNotices(restoreNotice, RestoreSavedStreamKey(StreamKeySlot.Also, _alsoKeyBox));
            }
            else if (!StreamKeyStore.Delete(StreamKeySlot.Also))
            {
                restoreNotice = JoinNotices(restoreNotice, "Could not clear the saved also-send-to key.");
            }
        }
        finally
        {
            _suppressStreamKeyPersist = false;
        }

        return restoreNotice;
    }

    private static string? JoinNotices(string? first, string? second) =>
        string.IsNullOrEmpty(first) ? second
        : string.IsNullOrEmpty(second) ? first
        : first + " " + second;

    private string? RestoreSavedStreamKey(StreamKeySlot slot, TextBox box)
    {
        SetKeyRestoreUnresolved(slot, false);
        var loaded = StreamKeyStore.TryLoad(slot);
        if (loaded.Found)
        {
            box.Text = loaded.Key;
            return null;
        }

        if (loaded.Unreadable)
        {
            box.Text = string.Empty;
            if (StreamKeyStore.MayExist(slot))
            {
                SetKeyRestoreUnresolved(slot, true);
                return slot == StreamKeySlot.Also
                    ? "Saved also-send-to key could not be read yet. It stays saved for the next try."
                    : "Saved stream key could not be read yet. It stays saved for the next try.";
            }

            return slot == StreamKeySlot.Also
                ? "Saved also-send-to key could not be restored. Enter it again."
                : "Saved stream key could not be restored. Enter it again.";
        }

        return null;
    }

    private bool IsKeyRestoreUnresolved(StreamKeySlot slot)
        => slot == StreamKeySlot.Also ? _alsoKeyRestoreUnresolved : _primaryKeyRestoreUnresolved;

    private void SetKeyRestoreUnresolved(StreamKeySlot slot, bool unresolved)
    {
        if (slot == StreamKeySlot.Also)
        {
            _alsoKeyRestoreUnresolved = unresolved;
        }
        else
        {
            _primaryKeyRestoreUnresolved = unresolved;
        }
    }

    private void OnSaveStreamKeyToggleChanged(StreamKeySlot slot)
    {
        if (_suppressStreamKeyPersist)
        {
            return;
        }

        if (!PersistSaveKeyPreferences())
        {
            _suppressStreamKeyPersist = true;
            try
            {
                if (slot == StreamKeySlot.Also)
                {
                    _saveAlsoStreamKeyToggle.Checked = !_saveAlsoStreamKeyToggle.Checked;
                }
                else
                {
                    _saveStreamKeyToggle.Checked = !_saveStreamKeyToggle.Checked;
                }

                UpdateStreamKeyLabels();
            }
            finally
            {
                _suppressStreamKeyPersist = false;
            }

            RefreshValidation();
            return;
        }

        UpdateStreamKeyLabels();
        PersistSavedStreamKey(slot);
        RefreshValidation();
    }

    private bool PersistSaveKeyPreferences()
    {
        try
        {
            if (!ConfigurationService.TryLoad(out var prefs))
            {
                _activityLabel.Text = "Could not save the Save key for reuse setting.";
                return false;
            }

            prefs.SaveKeyForReuse = _saveStreamKeyToggle.Checked;
            prefs.SaveAlsoKeyForReuse = _saveAlsoStreamKeyToggle.Checked;
            ConfigurationService.Save(prefs);
            return true;
        }
        catch (Exception)
        {
            _activityLabel.Text = "Could not save the Save key for reuse setting.";
            return false;
        }
    }

    /// <summary>Saves or clears one key. Returns the notice shown when that fails.</summary>
    private string? PersistSavedStreamKey(StreamKeySlot slot)
    {
        if (_suppressStreamKeyPersist)
        {
            return null;
        }

        var notice = PersistSavedStreamKeyCore(slot);
        if (slot == StreamKeySlot.Also)
        {
            _alsoKeySaveNotice = notice;
        }
        else
        {
            _primaryKeySaveNotice = notice;
        }

        return notice;
    }

    private string? PersistSavedStreamKeyCore(StreamKeySlot slot)
    {

        var enabled = slot == StreamKeySlot.Also
            ? _saveAlsoStreamKeyToggle.Checked
            : _saveStreamKeyToggle.Checked;
        var key = slot == StreamKeySlot.Also ? _alsoKeyBox.Text : _keyBox.Text;

        if (enabled && string.IsNullOrEmpty(key) && IsKeyRestoreUnresolved(slot))
        {
            return null;
        }

        if (!enabled || string.IsNullOrEmpty(key))
        {
            SetKeyRestoreUnresolved(slot, false);
            var also = slot == StreamKeySlot.Also;
            if (!StreamKeyStore.Delete(slot))
            {
                _activityLabel.Text = also
                    ? "Could not clear the saved also-send-to key."
                    : "Could not clear the saved stream key.";
                return _activityLabel.Text;
            }

            return null;
        }

        if (!StreamKeyStore.TrySave(slot, key, out var error))
        {
            // Keep the previously saved ciphertext; a failed re-save must not wipe it.
            var notice = string.IsNullOrWhiteSpace(error)
                ? "Could not save the stream key encrypted. It stays in this session only."
                : error;
            var savedName = slot == StreamKeySlot.Also ? "also-send-to key" : "stream key";
            if (File.Exists(StreamKeyStore.FilePath(slot)))
            {
                notice += $" The previously saved {savedName} will come back next time you open PulseCast.";
            }
            else if (StreamKeyStore.MayExist(slot))
            {
                notice += $" If an older {savedName} was saved, it may come back next time you open PulseCast.";
            }

            _activityLabel.Text = notice;
            return notice;
        }

        return null;
    }

    private void UpdateStreamKeyLabels()
    {
        var destination = _platformBox?.SelectedItem?.ToString() ?? OutputDestination.LocalTest;
        var primaryWhip = OutputDestination.ResolveProtocol(destination) == OutputProtocol.Whip;
        if (_saveStreamKeyToggle is { Checked: true })
        {
            _keyLabel.Text = primaryWhip
                ? "WHIP token (optional, reuse on)"
                : "Stream key (reuse on)";
        }
        else
        {
            _keyLabel.Text = primaryWhip
                ? "WHIP token (optional, not saved)"
                : "Stream key (not saved)";
        }

        if (_alsoKeyLabel is null)
        {
            return;
        }

        var also = _alsoSendToBox?.SelectedItem?.ToString();
        var whip = OutputDestination.ResolveProtocol(also) == OutputProtocol.Whip;
        if (_saveAlsoStreamKeyToggle is { Checked: true })
        {
            _alsoKeyLabel.Text = whip
                ? "Also WHIP token (optional, reuse on)"
                : "Also stream key (reuse on)";
        }
        else
        {
            _alsoKeyLabel.Text = whip
                ? "Also WHIP token (optional, not saved)"
                : "Also stream key (not saved)";
        }
    }

    private void WireValidation()
    {
        _urlBox.TextChanged += (_, _) => RefreshValidation();
        _keyBox.TextChanged += (_, _) =>
        {
            SetKeyRestoreUnresolved(StreamKeySlot.Primary, false);
            PersistSavedStreamKey(StreamKeySlot.Primary);
            RefreshValidation();
        };
        _alsoUrlBox.TextChanged += (_, _) => RefreshValidation();
        _alsoKeyBox.TextChanged += (_, _) =>
        {
            SetKeyRestoreUnresolved(StreamKeySlot.Also, false);
            PersistSavedStreamKey(StreamKeySlot.Also);
            RefreshValidation();
        };
        _encoderBox.SelectedIndexChanged += (_, _) => RefreshValidation();
        _bitrateBox.ValueChanged += (_, _) => RefreshValidation();
        _recordPathBox.TextChanged += (_, _) => RefreshValidation();
        _recordToggle.CheckedChanged += (_, _) => RefreshValidation();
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
        _hotkeyGoLiveBox.TextChanged += (_, _) =>
        {
            RebuildHotkeyDispatcher();
            RefreshValidation();
        };
        _hotkeyStopBox.TextChanged += (_, _) =>
        {
            RebuildHotkeyDispatcher();
            RefreshValidation();
        };
        _hotkeyMuteBox.TextChanged += (_, _) =>
        {
            RebuildHotkeyDispatcher();
            RefreshValidation();
        };
        _hotkeyLayoutBox.TextChanged += (_, _) =>
        {
            RebuildHotkeyDispatcher();
            RefreshValidation();
        };
        _hotkeySaveReplayBox.TextChanged += (_, _) =>
        {
            RebuildHotkeyDispatcher();
            RefreshValidation();
        };
        _hotkeyTakeBox.TextChanged += (_, _) =>
        {
            RebuildHotkeyDispatcher();
            RefreshValidation();
        };
        _streamService.Lanes.Changed += () =>
        {
            if (IsHandleCreated && !IsDisposed)
            {
                BeginInvoke(UpdateLaneStatusLabels);
            }
        };
    }

    private StreamConfig ReadConfigFromUi()
    {
        var mic = _micBox.SelectedItem as EndpointItem;
        var loop = _loopbackBox.SelectedItem as EndpointItem;
        var windowsCapture = _inputKindBox.SelectedIndex == 1;
        return new StreamConfig
        {
            ServerUrl = _urlBox.Text.Trim(),
            StreamKey = _keyBox.Text,
            Encoder = EncoderLabels.NormalizeSaved(_encoderBox.Text),
            BitrateKbps = (int)_bitrateBox.Value,
            InputKind = windowsCapture ? CaptureInputKind.WindowsCapture : CaptureInputKind.Synthetic,
            CaptureSourceDisplayName = _selectedCaptureName,
            MicrophoneDeviceId = mic?.Id,
            LoopbackDeviceId = loop?.Id,
            CaptureWidth = _selectedCaptureItem?.Size.Width > 0 ? _selectedCaptureItem.Size.Width : 1280,
            CaptureHeight = _selectedCaptureItem?.Size.Height > 0 ? _selectedCaptureItem.Size.Height : 720,
            Destination = _platformBox.SelectedItem?.ToString() ?? OutputDestination.LocalTest,
            Platform = OutputDestination.ToPlatform(_platformBox.SelectedItem?.ToString()),
            RecordLocally = _recordToggle.Checked || _saveACopyToggle.Checked
                || OutputDestination.IsRecordOnly(_platformBox.SelectedItem?.ToString()),
            // Keep the typed path when Save a copy is off so the next enable does not lose it.
            LocalRecordingPath = LocalRecordingPaths.PathToPersist(_recordPathBox.Text),
            TlsVerify = _tlsVerifyToggle.Checked,
            TlsCaFilePath = string.IsNullOrWhiteSpace(_tlsCaBox.Text) ? null : _tlsCaBox.Text.Trim(),
            AlsoSendTo = _alsoSendToBox.SelectedItem?.ToString() ?? DualOutput.Off,
            AlsoServerUrl = _alsoUrlBox.Text.Trim(),
            AlsoStreamKey = _alsoKeyBox.Text,
            ReplayBufferEnabled = _replayBufferToggle.Checked,
            ReplayBufferSeconds = (int)_replaySecondsBox.Value,
            VirtualCameraEnabled = _virtualCameraToggle.Checked,
            StudioModeEnabled = _studioModeToggle.Checked,
            StudioTransition = StudioMode.ParseTransition(_studioTransitionBox.SelectedItem?.ToString()),
            HotkeyGoLive = _hotkeyGoLiveBox.Text.Trim(),
            HotkeyStop = _hotkeyStopBox.Text.Trim(),
            HotkeyMute = _hotkeyMuteBox.Text.Trim(),
            HotkeyLayoutSwitch = _hotkeyLayoutBox.Text.Trim(),
            HotkeySaveReplay = _hotkeySaveReplayBox.Text.Trim(),
            HotkeyTake = _hotkeyTakeBox.Text.Trim()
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
            LayoutSwitch = string.IsNullOrWhiteSpace(_hotkeyLayoutBox.Text) ? "F7" : _hotkeyLayoutBox.Text.Trim(),
            SaveReplay = string.IsNullOrWhiteSpace(_hotkeySaveReplayBox.Text) ? "F11" : _hotkeySaveReplayBox.Text.Trim(),
            Take = string.IsNullOrWhiteSpace(_hotkeyTakeBox.Text) ? "F6" : _hotkeyTakeBox.Text.Trim()
        };
        _hotkeyDispatcher?.Dispose();
        if (!StudioHotkeys.TryValidateSet(hotkeys, out _))
        {
            _hotkeyDispatcher = null;
            return;
        }

        EnsureLocalControlSurface();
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
            loadWarningPlain: CurrentLoadWarningPlain,
            afterMuteChanged: SyncMixerMuteUiFromControlSurface,
            afterLayoutChanged: SyncLayoutUiFromControlSurface,
            saveReplay: ExecuteSaveReplay,
            take: ExecuteStudioTake,
            setPrivacyOff: SetPrivacyOffFromRemote,
            privacyOff: () => _streamService.Studio.IsPrivacyCoverVisible
                || _streamService.Preview.IsPrivacyCoverVisible,
            replayEnabled: () => _streamService.Replay.IsEnabled,
            studioEnabled: () => _streamService.Studio.IsEnabled,
            virtualCameraEnabled: () => _streamService.VirtualCamera.IsEnabled,
            alsoSendToPlain: () => _alsoSendToBox?.SelectedItem?.ToString())
        {
            BeginCommand = BeginRemoteCommand
        };
    }

    // Remote outcomes use fixed wording so paths and destination details stay on the PC.
    private Task<string?>? BeginRemoteCommand(string action) => action switch
    {
        "go-live" => GoLiveFromRemoteAsync(),
        "stop" => StopFromRemoteAsync(),
        "save-replay" => SaveReplayFromRemoteAsync(),
        _ => null
    };

    private bool IsStreamActive() =>
        _streamService.Status is StreamStatus.Starting or StreamStatus.Running or StreamStatus.Reconnecting;

    private async Task<string?> GoLiveFromRemoteAsync()
    {
        if (_startRequested || IsStreamActive())
        {
            return "PulseCast is already starting or streaming.";
        }

        if (!_startButton.Enabled)
        {
            return "PulseCast is not ready to go live. Check the setup on the PC.";
        }

        var start = StartStreamAsync();
        var generation = _uiGeneration;
        await start.ConfigureAwait(true);
        if (generation != _uiGeneration)
        {
            return "Going live was cancelled on the PC.";
        }

        return IsStreamActive() ? null : "PulseCast could not go live. Check the PC for details.";
    }

    private async Task<string?> StopFromRemoteAsync()
    {
        if (!_stopButton.Enabled && _stopInFlight.IsCompleted)
        {
            return null;
        }

        await (_stopButton.Enabled ? StopStreamAsync() : _stopInFlight).ConfigureAwait(true);
        return IsStreamActive() ? "PulseCast could not stop the stream. Check the PC." : null;
    }

    private async Task<string?> SaveReplayFromRemoteAsync()
    {
        if (_replaySaveInFlight)
        {
            return "A replay is already being saved.";
        }

        if (await SaveReplayAsync().ConfigureAwait(true))
        {
            return null;
        }

        return _streamService.Replay.IsEnabled
            ? "Could not save the replay. Check the PC for details."
            : "Replay is off. Turn it on in Advanced on the PC.";
    }

    private string? CurrentLoadWarningPlain()
    {
        if (!string.IsNullOrWhiteSpace(_loadWarning.PlainText))
        {
            return _loadWarning.PlainText;
        }

        var warning = _streamService.HealthMonitor.ActiveWarning;
        return warning is null ? null : warning.PlainStatus + " Next: " + warning.SuggestedAction + ".";
    }

    private void SetPrivacyOffFromRemote(bool privacyOff)
    {
        void Apply()
        {
            if (!privacyOff)
            {
                _activityLabel.Text = "Privacy stays off until the next Go live.";
                return;
            }

            if (_streamService.Preview.IsPrivacyCoverVisible)
            {
                return;
            }

            _privacyOffButton.PerformClick();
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
        _hotkeyDispatcher?.TryHandle((HotkeyKey)key, (HotkeyKey)modifiers) ?? false;

    /// <summary>Test hook for the form ProcessCmdKey path, including typing-target suppression.</summary>
    internal bool ProcessCmdKeyForTests(Keys keyData)
    {
        var msg = Message.Create(Handle, 0, IntPtr.Zero, IntPtr.Zero);
        return ProcessCmdKey(ref msg, keyData);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (IsDisposed || WinFormsHotkeys.IsTypingTarget(ActiveControl))
        {
            return base.ProcessCmdKey(ref msg, keyData);
        }

        var key = keyData & Keys.KeyCode;
        var modifiers = keyData & (Keys.Control | Keys.Shift | Keys.Alt);
        if (_hotkeyDispatcher is not null && _hotkeyDispatcher.TryHandle((HotkeyKey)key, (HotkeyKey)modifiers))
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

    private void ExecuteSaveReplay() => _ = SaveReplayAsync();

    private async Task<bool> SaveReplayAsync()
    {
        if (_replaySaveInFlight)
        {
            return false;
        }

        SyncReplayAndVirtualCameraServices();
        _replaySaveInFlight = true;
        ApplySaveReplayButtonState();
        _sessionStatus.Text = "Saving replay…";
        try
        {
            var result = await Task.Run(() =>
            {
                var ok = _streamService.Replay.TrySaveReplay(out var savedPath, out var saveError);
                return (ok, savedPath, saveError);
            }).ConfigureAwait(true);

            if (IsDisposed)
            {
                return result.ok;
            }

            if (result.ok)
            {
                _activityLabel.Text = "Saved replay: " + result.savedPath;
                _sessionStatus.Text = "Saved replay: " + result.savedPath;
                return true;
            }

            var message = string.IsNullOrWhiteSpace(result.saveError) ? "Could not save replay." : result.saveError;
            _activityLabel.Text = message;
            _sessionStatus.Text = message;
            return false;
        }
        catch (Exception)
        {
            if (!IsDisposed)
            {
                _activityLabel.Text = "Could not save replay.";
                _sessionStatus.Text = "Could not save replay.";
            }

            return false;
        }
        finally
        {
            _replaySaveInFlight = false;
            if (!IsDisposed)
            {
                ApplySaveReplayButtonState();
            }
        }
    }

    /// <summary>Test hook for live/busy editing state without starting FFmpeg.</summary>
    internal void SetEditingEnabledForTests(bool enabled) => SetEditingEnabled(enabled);

    private void ExecuteStudioTake()
    {
        if (!_studioModeToggle.Checked)
        {
            _sessionStatus.Text = "Studio mode is off — turn it on in Advanced before Take.";
            return;
        }

        if (!_streamService.Studio.Take(out var applied))
        {
            _sessionStatus.Text = "Nothing is staged in Studio Preview to take.";
            RefreshStudioLookLabels();
            return;
        }

        if (!string.IsNullOrWhiteSpace(applied) && applied.StartsWith("layout:", StringComparison.Ordinal))
        {
            var look = applied["layout:".Length..];
            for (var i = 0; i < _layoutBox.Items.Count; i++)
            {
                if (_layoutBox.Items[i] is NamedLayoutCatalog.Entry entry
                    && string.Equals(entry.DisplayName, look, StringComparison.OrdinalIgnoreCase))
                {
                    _streamService.Layouts.Apply(entry.Kind);
                    break;
                }
            }
        }

        RefreshLayoutHonestyLabel();
        RefreshStudioLookLabels();
        _activityLabel.Text = "Took studio preview to program.";
    }

    private sealed class MainFormSessionCommands : ISessionCommands
    {
        private readonly MainForm _form;

        public MainFormSessionCommands(MainForm form) => _form = form;

        public void GoLive() => _form.ExecuteGoLiveFromHotkey();
        public void Stop() => _form.ExecuteStopFromHotkey();
        public void ToggleMute() => _form.ExecuteMuteToggleFromHotkey();
        public void SwitchLayout() => _form.ExecuteLayoutSwitchFromHotkey();
        public void SaveReplay() => _form.ExecuteSaveReplay();
        public void Take() => _form.ExecuteStudioTake();
    }

    private void RefreshValidation()
    {
        if (_startRequested
            || _streamService.Status is StreamStatus.Starting or StreamStatus.Running or StreamStatus.Reconnecting
            || _streamService.Lanes.AnyBusy)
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
            _sessionStatus.Text = DiagnosticRedactor.Redact(
                _streamService.LastFailure,
                config.StreamKey,
                config.AlsoStreamKey);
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

        if (_startRequested
            || _streamService.Status is StreamStatus.Starting or StreamStatus.Running or StreamStatus.Reconnecting
            || _streamService.Lanes.AnyBusy)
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
                _sessionStatus.Text = DiagnosticRedactor.RedactException(ex, config.StreamKey, config.AlsoStreamKey);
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
        string? keyNotice = null;

        try
        {
            try
            {
                var prefs = config.ToPreferences();
                prefs.AdvancedSettingsVisible = _advancedToggle.Checked;
                prefs.FirstRunCompleted = true;
                prefs.SaveKeyForReuse = _saveStreamKeyToggle.Checked;
                prefs.SaveAlsoKeyForReuse = _saveAlsoStreamKeyToggle.Checked;
                ConfigurationService.Save(prefs);
                var primaryNotice = PersistSavedStreamKey(StreamKeySlot.Primary);
                keyNotice = JoinNotices(primaryNotice, PersistSavedStreamKey(StreamKeySlot.Also));
                if (keyNotice is not null)
                {
                    _activityLabel.Text = keyNotice;
                }
            }
            catch (Exception saveEx) when (saveEx is IOException or UnauthorizedAccessException)
            {
                // Preferences are non-essential; a read-only install dir must not block streaming.
                _activityLabel.Text = "Could not save preferences; continuing with start.";
                keyNotice = JoinNotices(_primaryKeySaveNotice, _alsoKeySaveNotice);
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
            _sessionStatus.Text = DiagnosticRedactor.RedactException(ex, config.StreamKey, config.AlsoStreamKey);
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
            var encoderNote = string.IsNullOrWhiteSpace(_streamService.LastEncoderSelectionExplanation)
                ? string.Empty
                : " · " + _streamService.LastEncoderSelectionExplanation;
            _activityLabel.Text = "Launch args: " + _streamService.LaunchArgumentsRedacted + encoderNote;
        }

        ApplyStatusToUi(_streamService.Status, config.StreamKey);
        if (keyNotice is not null && _activityLabel.Text != keyNotice)
        {
            // Keep a failed key save visible ahead of the launch details.
            _activityLabel.Text = JoinNotices(keyNotice, _activityLabel.Text);
        }
    }

    private Task _stopInFlight = Task.CompletedTask;

    private Task StopStreamAsync() => _stopInFlight = StopStreamCoreAsync();

    private async Task StopStreamCoreAsync()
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
            _sessionStatus.Text = DiagnosticRedactor.RedactException(ex, _keyBox.Text, _alsoKeyBox.Text);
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
    }

    private void OnHealthChanged(StreamHealthWarning? warning)
    {
        if (IsDisposed) return;
        if (InvokeRequired)
        {
            BeginInvoke(() => OnHealthChanged(warning));
            return;
        }

        if (warning is null)
        {
            _healthStatus.Text = string.Empty;
            _stepDownButton.Visible = false;
            _stepDownButton.Enabled = false;
            return;
        }

        _healthStatus.Text = warning.PlainStatus + " Next: " + warning.SuggestedAction + ".";
        _stepDownButton.Visible = true;
        _stepDownButton.Enabled = _streamService.Status == StreamStatus.Running;
        _activityLabel.Text = warning.PlainStatus;
    }

    private void ApplyStepDownFromUi()
    {
        var current = (int)_bitrateBox.Value;
        var result = _streamService.ApplyVideoQualityStepDown(current);
        _bitrateBox.Value = Math.Clamp(
            result.NewBitrateKbps,
            StreamConfigValidator.MinBitrateKbps,
            StreamConfigValidator.MaxBitrateKbps);
        _healthStatus.Text = result.Explanation;
        _activityLabel.Text = result.Explanation;
        _footerLabel.Text = result.FooterText;
        _stepDownButton.Enabled = false;
        if (!result.Decreased)
        {
            _stepDownButton.Visible = false;
        }
    }

    private void ApplyStatusToUi(StreamStatus status, string? streamKey)
    {
        var failure = DiagnosticRedactor.Redact(
            _streamService.LastFailure,
            streamKey,
            _alsoKeyBox?.Text);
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
        ApplyLiveBadge(status);

        var busy = status is StreamStatus.Starting or StreamStatus.Running or StreamStatus.Reconnecting
                   || _streamService.Lanes.AnyBusy;
        SetEditingEnabled(!busy);
        _stopButton.Enabled = busy || status == StreamStatus.Failed
                              || _streamService.Lanes.Primary.Status == StreamStatus.Failed
                              || _streamService.Lanes.Also?.Status == StreamStatus.Failed;
        UpdateLaneStatusLabels();
        if (status is StreamStatus.Stopped or StreamStatus.Failed or StreamStatus.Starting)
        {
            if (status is StreamStatus.Stopped or StreamStatus.Failed)
            {
                var summary = _streamService.LastPostStreamSummary;
                if (!string.IsNullOrWhiteSpace(summary) &&
                    !summary.StartsWith("No overload", StringComparison.OrdinalIgnoreCase))
                {
                    _activityLabel.Text = summary;
                }
            }

            // Stopped and Failed must drop the live overload line. Leaving it up made a
            // finished session look still overloaded. Starting clears the previous session too.
            _healthStatus.Text = string.Empty;
            _stepDownButton.Visible = false;
            _stepDownButton.Enabled = false;
        }
        else if (status == StreamStatus.Running && _streamService.LastHealthWarning is { } warning)
        {
            _healthStatus.Text = warning.PlainStatus + " Next: " + warning.SuggestedAction + ".";
            _stepDownButton.Visible = true;
            _stepDownButton.Enabled = true;
        }

        if (!busy)
        {
            RefreshValidation();
        }
    }

    private void SetEditingEnabled(bool enabled)
    {
        _urlBox.Enabled = enabled;
        _keyBox.Enabled = enabled;
        _saveStreamKeyToggle.Enabled = enabled;
        _saveAlsoStreamKeyToggle.Enabled = enabled && DualOutput.IsEnabled(_alsoSendToBox.SelectedItem?.ToString());
        _replayBufferToggle.Enabled = enabled;
        _virtualCameraToggle.Enabled = enabled;
        _studioModeToggle.Enabled = enabled;
        _hotkeyGoLiveBox.Enabled = enabled;
        _hotkeyStopBox.Enabled = enabled;
        _hotkeyMuteBox.Enabled = enabled;
        _hotkeyLayoutBox.Enabled = enabled;
        _hotkeySaveReplayBox.Enabled = enabled;
        _hotkeyTakeBox.Enabled = enabled;
        ApplySaveReplayButtonState();
        _encoderBox.Enabled = enabled;
        _bitrateBox.Enabled = enabled;
        _inputKindBox.Enabled = enabled;
        _micBox.Enabled = enabled;
        _loopbackBox.Enabled = enabled;
        _pickSourceButton.Enabled = enabled;
        _platformBox.Enabled = enabled;
        _alsoSendToBox.Enabled = enabled;
        _advancedToggle.Enabled = enabled;
        _recordToggle.Enabled = enabled;
        _saveACopyToggle.Enabled = enabled;
        _recordPathBox.Enabled = enabled && (_recordToggle.Checked
            || OutputDestination.IsRecordOnly(_platformBox.SelectedItem?.ToString()));
        _tlsVerifyToggle.Enabled = enabled;
        _tlsCaBox.Enabled = enabled;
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
            _saveStreamKeyToggle.Enabled = false;
            _saveAlsoStreamKeyToggle.Enabled = false;
            _alsoUrlBox.Enabled = false;
            _alsoKeyBox.Enabled = false;
            _replaySecondsBox.Enabled = false;
            _studioTransitionBox.Enabled = false;
        }
    }

    private void ApplyLiveBadge(StreamStatus status)
    {
        _sessionBadge.Text = status switch
        {
            StreamStatus.Starting => "Starting",
            StreamStatus.Running => "Live",
            StreamStatus.Failed => "Failed",
            StreamStatus.Reconnecting => "Reconnecting",
            StreamStatus.Stopped => "Ready",
            _ => "Ready"
        };
        _sessionBadge.Tag = status == StreamStatus.Running ? "live" : "accent";
        if (_sessionBadge.Parent is not null)
        {
            ApplyThemeToControl(_sessionBadge, AppTheme.Current(_isLightTheme));
        }
    }

    private void ApplyTheme()
    {
        var theme = AppTheme.Current(_isLightTheme);
        BackColor = theme.Background;
        ForeColor = theme.Foreground;
        AppTheme.ApplyToControl(_root, theme);
        _previewSurface?.ApplyTheme(theme.Preview, theme.Muted);
        _layerInspector?.ApplyTheme(theme);
        _audioMixerStrip?.ApplyTheme(theme);
    }

    private static void ApplyThemeToControl(Control control, ThemeColors theme)
        => AppTheme.ApplyToControl(control, theme);

    private static Panel CreateCardPanel() => new()
    {
        Dock = DockStyle.Fill,
        Padding = AppTheme.CardPadding,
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

        var font = new Font(AppTheme.FontFamily, size, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Point);
        _fontCache[key] = font;
        return font;
    }
}
