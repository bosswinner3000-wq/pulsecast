using PulseCast.App.Services;

namespace PulseCast.App.UI;

/// <summary>Connects <see cref="QuietUpdater"/> to the window without adding controls.</summary>
internal sealed class QuietUpdateHost : IDisposable
{
    private readonly MainForm _form;
    private readonly QuietUpdater _updater;
    private readonly Control? _line;
    private readonly string _idleText;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 1000 };
    private bool _busyAtClose;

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
        _ = _updater.CheckOnceAsync();
        _timer.Start();
    }

    internal void Refresh()
    {
        if (_line is null || _line.IsDisposed) return;
        var text = _updater.StatusFor(_form.BlocksUpdate) ?? _idleText;
        if (_line.Text != text) _line.Text = text;
    }

    private void OnClosing(object? sender, FormClosingEventArgs e) =>
        // An update started during Windows shutdown could be cut off, so leave it for next launch.
        _updater.NoteCloseRequested(_form.BlocksUpdate || e.CloseReason == CloseReason.WindowsShutDown);

    private void OnClosed(object? sender, FormClosedEventArgs e)
    {
        _timer.Stop();
        _busyAtClose = _form.BlocksUpdate;
    }

    public bool Finish() => _updater.TryApplyAtExit(_busyAtClose);

    public void Dispose()
    {
        _timer.Dispose();
        _form.FormClosing -= OnClosing;
        _form.FormClosed -= OnClosed;
    }
}
