using System.Drawing;
using System.Windows.Forms;
using PulseCast.App.Capture;
using PulseCast.App.Capture.Camera;

namespace PulseCast.App.UI;

/// <summary>
/// Short sources list + light inspector (opacity / crop / hide / rearrange).
/// No Studio Mode, no collection manager — lives beside the large preview.
/// </summary>
public sealed class LayerInspectorPanel : Panel
{
    private readonly PreviewLayerGraph _graph;
    private readonly CameraDeviceHub? _cameras;
    private readonly VerticalCanvas? _vertical;
    private readonly ListBox _list = new();
    private readonly ComboBox _addBox = new();
    private readonly Button _addButton = new();
    private readonly Button _removeButton = new();
    private readonly Button _moveUpButton = new();
    private readonly Button _moveDownButton = new();
    private readonly CheckBox _visibleBox = new();
    private readonly TrackBar _opacityBar = new();
    private readonly Label _opacityValue = new();
    private readonly NumericUpDown _cropLeft = new();
    private readonly NumericUpDown _cropTop = new();
    private readonly NumericUpDown _cropRight = new();
    private readonly NumericUpDown _cropBottom = new();
    private readonly TextBox _textBox = new();
    private readonly Label _honestyLabel = new();
    private readonly Label _titleLabel = new();
    private readonly List<PreviewLayer> _captureIssueSubscriptions = new();
    private bool _suppressUi;
    private bool _editVertical;
    private bool _pruningPlacements;

    public LayerInspectorPanel(PreviewLayerGraph graph)
        : this(graph, cameras: null, vertical: null)
    {
    }

    public LayerInspectorPanel(PreviewLayerGraph graph, VerticalCanvas? vertical)
        : this(graph, cameras: null, vertical)
    {
    }

    public LayerInspectorPanel(
        PreviewLayerGraph graph,
        CameraDeviceHub? cameras,
        VerticalCanvas? vertical = null)
    {
        _graph = graph ?? throw new ArgumentNullException(nameof(graph));
        _cameras = cameras;
        _vertical = vertical;
        Name = "layerInspectorPanel";
        Tag = "surface";
        Padding = new Padding(12);
        _graph.Changed += OnGraphChanged;
        if (_vertical is not null)
        {
            _vertical.Changed += OnGraphChanged;
        }

        Disposed += (_, _) =>
        {
            _graph.Changed -= OnGraphChanged;
            if (_vertical is not null)
            {
                _vertical.Changed -= OnGraphChanged;
            }

            foreach (var layer in _captureIssueSubscriptions)
            {
                layer.CaptureIssueChanged -= OnCaptureIssueChanged;
            }

            _captureIssueSubscriptions.Clear();
        };

        BuildUi();
        RefreshFromGraph();
    }

    public bool EditVertical => _editVertical;

    public void SetEditVertical(bool editVertical)
    {
        if (_editVertical == editVertical)
        {
            return;
        }

        _editVertical = editVertical;
        RefreshFromGraph();
    }

    private void OnGraphChanged()
    {
        if (_vertical is not null && !_pruningPlacements)
        {
            _pruningPlacements = true;
            try
            {
                _vertical.PrunePlacements(_graph.Layers.Select(layer => layer.Id));
            }
            finally
            {
                _pruningPlacements = false;
            }
        }

        if (IsHandleCreated && InvokeRequired)
        {
            BeginInvoke(RefreshFromGraph);
        }
        else
        {
            RefreshFromGraph();
        }
    }

    private void OnCaptureIssueChanged()
    {
        if (IsDisposed || Disposing)
        {
            return;
        }

        if (IsHandleCreated && InvokeRequired)
        {
            BeginInvoke(RefreshHonestyLabel);
            return;
        }

        RefreshHonestyLabel();
    }

    private void SyncCaptureIssueSubscriptions()
    {
        foreach (var layer in _captureIssueSubscriptions)
        {
            layer.CaptureIssueChanged -= OnCaptureIssueChanged;
        }

        _captureIssueSubscriptions.Clear();
        foreach (var layer in _graph.Layers)
        {
            layer.CaptureIssueChanged += OnCaptureIssueChanged;
            _captureIssueSubscriptions.Add(layer);
        }
    }

    public void ApplyTheme(ThemeColors theme)
    {
        BackColor = theme.Surface;
        ForeColor = theme.Foreground;
        AppTheme.ApplyToControl(this, theme);
        _titleLabel.ForeColor = theme.Foreground;
        _honestyLabel.ForeColor = theme.Muted;
        _opacityValue.ForeColor = theme.Muted;
        AppTheme.StyleCheckBox(_visibleBox, theme);
        AppTheme.StyleTrackBar(_opacityBar, theme);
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

    private void BuildUi()
    {
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 8,
            Tag = "surface"
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 22F));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 32F));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 40F));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 28F));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36F));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 56F));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 28F));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36F));

        _titleLabel.Text = "Sources";
        _titleLabel.Name = "layersTitleLabel";
        _titleLabel.Dock = DockStyle.Fill;
        _titleLabel.Font = new Font(AppTheme.FontFamily, 11F, FontStyle.Bold, GraphicsUnit.Point);
        _titleLabel.Tag = "heading";
        _titleLabel.AccessibleName = "Sources";

        var addRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0),
            Tag = "surface"
        };
        addRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        addRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 56F));

        _addBox.Name = "addLayerComboBox";
        _addBox.Dock = DockStyle.Fill;
        _addBox.DropDownStyle = ComboBoxStyle.DropDownList;
        _addBox.FlatStyle = FlatStyle.Flat;
        _addBox.Tag = "input";
        _addBox.AccessibleName = "Add source";
        _addBox.AccessibleDescription =
            "Choose a plain-name source. Your screen and Window stay in Settings; cameras and capture cards bind by plain name; connect a phone with Use my phone.";
        foreach (var entry in SourceCatalog.Addable)
        {
            _addBox.Items.Add(entry);
        }

        _addBox.DisplayMember = nameof(SourceCatalog.Entry.DisplayName);
        _addBox.SelectedIndex = 0;

        _addButton.Name = "addLayerButton";
        _addButton.Text = "Add";
        _addButton.Dock = DockStyle.Fill;
        _addButton.FlatStyle = FlatStyle.Flat;
        _addButton.Tag = "secondary";
        _addButton.AccessibleName = "Add source";
        _addButton.Click += (_, _) =>
        {
            if (_addBox.SelectedItem is SourceCatalog.Entry entry)
            {
                var layer = _graph.AddFromSource(entry.Kind);
                if (_cameras is not null
                    && CameraLayerBinder.KindForLayer(layer.Kind) is { } deviceKind)
                {
                    CameraLayerBinder.TryBindFromHub(layer, _cameras, deviceKind);
                    _graph.NotifyMutated();
                }
            }
        };
        addRow.Controls.Add(_addBox, 0, 0);
        addRow.Controls.Add(_addButton, 1, 0);

        _list.Name = "layerListBox";
        _list.Dock = DockStyle.Fill;
        _list.IntegralHeight = false;
        _list.Tag = "input";
        _list.AccessibleName = "Source list";
        _list.AccessibleDescription = "Show, hide, or rearrange sources on the large preview. No collection manager.";
        _list.SelectedIndexChanged += (_, _) =>
        {
            if (_suppressUi || _list.SelectedItem is not LayerItem item)
            {
                return;
            }

            _graph.Select(item.Id);
            PushInspectorFromSelection();
        };

        var actionRow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Margin = new Padding(0),
            Tag = "surface"
        };
        _visibleBox.Name = "layerVisibleCheckBox";
        _visibleBox.Text = "Show";
        _visibleBox.AutoSize = true;
        _visibleBox.Tag = "muted";
        _visibleBox.CheckedChanged += (_, _) =>
        {
            if (_suppressUi || _graph.Selected is null)
            {
                return;
            }

            _graph.SetVisible(_graph.Selected.Id, _visibleBox.Checked);
        };
        _removeButton.Name = "removeLayerButton";
        _removeButton.Text = "Remove";
        _removeButton.AutoSize = true;
        _removeButton.FlatStyle = FlatStyle.Flat;
        _removeButton.Tag = "secondary";
        _removeButton.Click += (_, _) =>
        {
            if (_graph.Selected is not null)
            {
                var id = _graph.Selected.Id;
                _graph.Remove(id);
                _vertical?.RemovePlacement(id);
            }
        };
        _moveUpButton.Name = "moveLayerUpButton";
        _moveUpButton.Text = "Up";
        _moveUpButton.AutoSize = true;
        _moveUpButton.FlatStyle = FlatStyle.Flat;
        _moveUpButton.Tag = "secondary";
        _moveUpButton.AccessibleName = "Move source up";
        _moveUpButton.AccessibleDescription = "Move the selected source earlier in the preview list.";
        _moveUpButton.Click += (_, _) =>
        {
            if (_graph.Selected is not null)
            {
                _graph.MoveEarlier(_graph.Selected.Id);
            }
        };
        _moveDownButton.Name = "moveLayerDownButton";
        _moveDownButton.Text = "Down";
        _moveDownButton.AutoSize = true;
        _moveDownButton.FlatStyle = FlatStyle.Flat;
        _moveDownButton.Tag = "secondary";
        _moveDownButton.AccessibleName = "Move source down";
        _moveDownButton.AccessibleDescription = "Move the selected source later in the preview list so it paints on top.";
        _moveDownButton.Click += (_, _) =>
        {
            if (_graph.Selected is not null)
            {
                _graph.MoveLater(_graph.Selected.Id);
            }
        };
        actionRow.Controls.Add(_visibleBox);
        actionRow.Controls.Add(_removeButton);
        actionRow.Controls.Add(_moveUpButton);
        actionRow.Controls.Add(_moveDownButton);

        var opacityRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 1,
            Margin = new Padding(0),
            Tag = "surface"
        };
        opacityRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 58F));
        opacityRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        opacityRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 40F));
        var opacityLabel = new Label
        {
            Text = "Opacity",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            Tag = "muted"
        };
        _opacityBar.Name = "layerOpacityTrackBar";
        _opacityBar.Dock = DockStyle.Fill;
        _opacityBar.Minimum = 0;
        _opacityBar.Maximum = 100;
        _opacityBar.TickStyle = TickStyle.None;
        _opacityBar.Tag = "input";
        _opacityBar.AccessibleName = "Layer opacity";
        _opacityBar.ValueChanged += (_, _) =>
        {
            if (_suppressUi || _graph.Selected is null)
            {
                return;
            }

            _opacityValue.Text = _opacityBar.Value + "%";
            _graph.SetOpacity(_graph.Selected.Id, _opacityBar.Value / 100f);
        };
        _opacityValue.Text = "100%";
        _opacityValue.Dock = DockStyle.Fill;
        _opacityValue.TextAlign = ContentAlignment.MiddleRight;
        _opacityValue.Tag = "muted";
        opacityRow.Controls.Add(opacityLabel, 0, 0);
        opacityRow.Controls.Add(_opacityBar, 1, 0);
        opacityRow.Controls.Add(_opacityValue, 2, 0);

        var cropRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 4,
            RowCount = 2,
            Margin = new Padding(0),
            Tag = "surface"
        };
        for (var i = 0; i < 4; i++)
        {
            cropRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25F));
        }

        cropRow.RowStyles.Add(new RowStyle(SizeType.Absolute, 18F));
        cropRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        cropRow.Controls.Add(MakeMuted("Crop L"), 0, 0);
        cropRow.Controls.Add(MakeMuted("Crop T"), 1, 0);
        cropRow.Controls.Add(MakeMuted("Crop R"), 2, 0);
        cropRow.Controls.Add(MakeMuted("Crop B"), 3, 0);
        ConfigureCrop(_cropLeft, "layerCropLeft");
        ConfigureCrop(_cropTop, "layerCropTop");
        ConfigureCrop(_cropRight, "layerCropRight");
        ConfigureCrop(_cropBottom, "layerCropBottom");
        cropRow.Controls.Add(_cropLeft, 0, 1);
        cropRow.Controls.Add(_cropTop, 1, 1);
        cropRow.Controls.Add(_cropRight, 2, 1);
        cropRow.Controls.Add(_cropBottom, 3, 1);
        EventHandler cropChanged = (_, _) =>
        {
            if (_suppressUi)
            {
                return;
            }

            var left = (float)_cropLeft.Value / 100f;
            var top = (float)_cropTop.Value / 100f;
            var right = (float)_cropRight.Value / 100f;
            var bottom = (float)_cropBottom.Value / 100f;
            if (_editVertical && _vertical is not null)
            {
                _vertical.SetCrop(left, top, right, bottom);
                return;
            }

            if (_graph.Selected is null)
            {
                return;
            }

            _graph.SetCrop(_graph.Selected.Id, left, top, right, bottom);
        };
        _cropLeft.ValueChanged += cropChanged;
        _cropTop.ValueChanged += cropChanged;
        _cropRight.ValueChanged += cropChanged;
        _cropBottom.ValueChanged += cropChanged;

        _textBox.Name = "layerTextBox";
        _textBox.Dock = DockStyle.Fill;
        _textBox.Tag = "input";
        _textBox.AccessibleName = "Text layer content";
        _textBox.PlaceholderText = "Text content";
        _textBox.TextChanged += (_, _) =>
        {
            if (_suppressUi || _graph.Selected is null || _graph.Selected.Kind != PreviewLayerKind.Text)
            {
                return;
            }

            _graph.SetText(_graph.Selected.Id, _textBox.Text);
        };

        _honestyLabel.Name = "layerHonestyLabel";
        _honestyLabel.Dock = DockStyle.Fill;
        _honestyLabel.AutoEllipsis = true;
        _honestyLabel.Tag = "muted";
        _honestyLabel.Text =
            "No Studio Mode. Cameras and cards appear by plain name; connect a phone with Use my phone.";

        layout.Controls.Add(_titleLabel, 0, 0);
        layout.Controls.Add(addRow, 0, 1);
        layout.Controls.Add(_list, 0, 2);
        layout.Controls.Add(actionRow, 0, 3);
        layout.Controls.Add(opacityRow, 0, 4);
        layout.Controls.Add(cropRow, 0, 5);
        layout.Controls.Add(_textBox, 0, 6);
        layout.Controls.Add(_honestyLabel, 0, 7);
        Controls.Add(layout);
    }

    private static Label MakeMuted(string text) => new()
    {
        Text = text,
        Dock = DockStyle.Fill,
        TextAlign = ContentAlignment.MiddleLeft,
        Tag = "muted"
    };

    private static void ConfigureCrop(NumericUpDown box, string name)
    {
        box.Name = name;
        box.Dock = DockStyle.Fill;
        box.Minimum = 0;
        box.Maximum = 90;
        box.DecimalPlaces = 0;
        box.Tag = "input";
        box.AccessibleName = name;
    }

    private void RefreshFromGraph()
    {
        SyncCaptureIssueSubscriptions();
        _suppressUi = true;
        try
        {
            var selectedId = _graph.Selected?.Id;
            _list.BeginUpdate();
            _list.Items.Clear();
            foreach (var layer in _graph.Layers)
            {
                var item = new LayerItem(layer.Id, FormatLabel(layer));
                _list.Items.Add(item);
                if (layer.Id == selectedId)
                {
                    _list.SelectedItem = item;
                }
            }

            _list.EndUpdate();
            PushInspectorFromSelection();
        }
        finally
        {
            _suppressUi = false;
        }
    }

    private void PushInspectorFromSelection()
    {
        var layer = _graph.Selected;
        var enabled = layer is not null;
        _visibleBox.Enabled = enabled;
        _opacityBar.Enabled = enabled;
        var cropEnabled = enabled || (_editVertical && _vertical is not null);
        _cropLeft.Enabled = cropEnabled;
        _cropTop.Enabled = cropEnabled;
        _cropRight.Enabled = cropEnabled;
        _cropBottom.Enabled = cropEnabled;
        _removeButton.Enabled = enabled;
        var selectedIndex = -1;
        if (layer is not null)
        {
            var layers = _graph.Layers;
            for (var i = 0; i < layers.Count; i++)
            {
                if (layers[i].Id == layer.Id)
                {
                    selectedIndex = i;
                    break;
                }
            }
        }

        _moveUpButton.Enabled = selectedIndex > 0;
        _moveDownButton.Enabled = selectedIndex >= 0 && selectedIndex < _graph.Layers.Count - 1;
        _textBox.Enabled = layer?.Kind == PreviewLayerKind.Text;

        if (_editVertical && _vertical is not null)
        {
            _vertical.CopyCrop(out var cropLeft, out var cropTop, out var cropRight, out var cropBottom);
            _cropLeft.Value = (decimal)Math.Round(cropLeft * 100);
            _cropTop.Value = (decimal)Math.Round(cropTop * 100);
            _cropRight.Value = (decimal)Math.Round(cropRight * 100);
            _cropBottom.Value = (decimal)Math.Round(cropBottom * 100);
        }

        if (layer is null)
        {
            RefreshHonestyLabel();
            return;
        }

        _visibleBox.Checked = layer.Visible;
        _opacityBar.Value = (int)Math.Round(Math.Clamp(layer.Opacity, 0f, 1f) * 100);
        _opacityValue.Text = _opacityBar.Value + "%";
        if (!_editVertical)
        {
            _cropLeft.Value = (decimal)Math.Round(layer.CropLeft * 100);
            _cropTop.Value = (decimal)Math.Round(layer.CropTop * 100);
            _cropRight.Value = (decimal)Math.Round(layer.CropRight * 100);
            _cropBottom.Value = (decimal)Math.Round(layer.CropBottom * 100);
        }
        _textBox.Text = layer.Kind == PreviewLayerKind.Text ? layer.TextContent : string.Empty;
        RefreshHonestyLabel();
    }

    private void RefreshHonestyLabel()
    {
        var layer = _graph.Selected;
        if (layer is null)
        {
            _honestyLabel.Text = _editVertical
                ? "Vertical crop reframes the portrait canvas. Landscape layer crop is unchanged."
                : "No Studio Mode. Add a short source; drag it on the preview.";
            return;
        }

        _honestyLabel.Text = layer.IsDeviceStub
            ? layer.HonestyNote
            : "Crop and opacity stay here — rearrange with Up/Down on the big preview list.";
    }

    private static string FormatLabel(PreviewLayer layer)
    {
        var mark = layer.Visible ? "" : "(hidden) ";
        return mark + layer.DisplayName;
    }

    private sealed record LayerItem(string Id, string Label)
    {
        public override string ToString() => Label;
    }
}
