using PulseCast.App.Services;

namespace PulseCast.App.UI;

/// <summary>Connects <see cref="QuietUpdater"/> to the window. Controls are added only when there is something to show.</summary>
internal sealed class QuietUpdateHost : IDisposable
{
    private readonly MainForm _form;
    private readonly QuietUpdater _updater;
    private readonly Control? _line;
    private readonly string _idleText;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 1000 };
    private bool _busyAtClose;
    private Panel? _bar;
    private Label? _barText;
    private Button? _rollback;
    private bool? _barLight;
    private ToolTip? _checks;

    public QuietUpdateHost(MainForm form, QuietUpdater updater)
    {
        _form = form;
        _updater = updater;
        _line = form.Controls.Find("chromeWorkflowHint", true).FirstOrDefault();
        _idleText = _line?.Text ?? string.Empty;
        _timer.Tick += (_, _) => Refresh();
        form.FormClosing += OnClosing;
        form.FormClosed += OnClosed;
    }

    public void Start()
    {
        _form.Session.CleanSessionCompleted += _updater.NoteCleanSession;
        if (_updater.CanRollback(false) || SafeMode.IsActive) AddBar();
        _ = _updater.CheckOnceAsync();
        Refresh();
        _timer.Start();
    }

    internal void Refresh()
    {
        if (_line is null || _line.IsDisposed) return;
        var busy = _form.BlocksUpdate;
        var status = _updater.StatusFor(busy);
        if (_bar is not null && _barText is not null && _rollback is not null)
        {
            var canRollback = _updater.CanRollback(busy);
            var inBar = status is not null && (canRollback || SafeMode.IsActive);
            if (inBar && _barText.Text != status)
            {
                _barText.Text = status;
                _rollback.AccessibleDescription = status;
            }

            _rollback.Visible = canRollback;
            _bar.Visible = inBar;
            var light = _form.BackColor == AppTheme.Light.Background;
            if (_barLight != light)
            {
                _barLight = light;
                AppTheme.ApplyToControl(_bar, AppTheme.Current(light));
            }
            if (inBar) status = null;
        }

        var text = status ?? _idleText;
        if (_line.Text == text) return;
        _line.Text = text;
        if (_updater.PassedChecks.Count == 0) return;
        var checks = status is null ? null : string.Join(Environment.NewLine, _updater.PassedChecks.Select(c => "✓ " + c));
        _checks ??= new ToolTip();
        _checks.SetToolTip(_line, checks);
        _line.AccessibleDescription = checks;
    }

    private void AddBar()
    {
        _bar = new Panel { Name = "updateSafetyBar", Dock = DockStyle.Top, Height = SafeMode.IsActive ? 60 : 44, Padding = new Padding(AppTheme.SpaceLg, 6, AppTheme.SpaceLg, 6), Tag = "surface" };
        _barText = new Label { Name = "updateSafetyText", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false, AutoEllipsis = true };
        _rollback = new Button { Name = "rollbackButton", Dock = DockStyle.Right, Width = 120, Text = QuietUpdater.RollbackButtonText, AccessibleName = "Go back to the previous version", Tag = "secondary" };
        _rollback.Click += (_, _) =>
        {
            if (_updater.RequestRollback(_form.BlocksUpdate)) _form.Close();
            else Refresh();
        };
        _bar.Controls.Add(_barText);
        _bar.Controls.Add(_rollback);
        _form.Controls.Add(_bar); // added last so it docks above the filled root
    }

    private void OnClosing(object? sender, FormClosingEventArgs e) =>
        // An update started during Windows shutdown could be cut off, so leave it for next launch.
        _updater.NoteCloseRequested(_form.WasBusyAtClose || _form.BlocksUpdate || e.CloseReason == CloseReason.WindowsShutDown);

    private void OnClosed(object? sender, FormClosedEventArgs e)
    {
        _timer.Stop();
        _busyAtClose = _form.WasBusyAtClose || _form.BlocksUpdate;
    }

    public bool Finish() => _updater.TryApplyAtExit(_busyAtClose);

    public void Dispose()
    {
        _timer.Dispose();
        _checks?.Dispose();
        _form.Session.CleanSessionCompleted -= _updater.NoteCleanSession;
        _form.FormClosing -= OnClosing;
        _form.FormClosed -= OnClosed;
    }
}
