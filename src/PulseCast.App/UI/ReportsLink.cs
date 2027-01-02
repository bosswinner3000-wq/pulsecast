using PulseCast.App.Services;

namespace PulseCast.App.UI;

/// <summary>WinForms hooks for <see cref="LocalReports"/>.</summary>
internal static class ReportsLink
{
    internal const string ControlName = "openReportsFolderLink";
    private const string Caption = "Open reports folder";

    public static void AddTo(TableLayoutPanel layout, Func<bool>? open = null)
    {
        open ??= () => new LocalReports(LocalReports.DefaultFolder).TryOpenFolder();
        var link = new LinkLabel
        {
            Name = ControlName,
            Text = Caption,
            AccessibleName = Caption,
            AccessibleDescription = "Opens the folder with crash and performance reports. Reports stay on this PC.",
            AutoSize = true,
            TabStop = true,
            Tag = "accent",
            Margin = new Padding(0, 8, 0, 4)
        };
        // The theme sets ForeColor; links draw with their own colors.
        link.ForeColorChanged += (_, _) =>
            link.LinkColor = link.ActiveLinkColor = link.VisitedLinkColor = link.ForeColor;
        link.LinkClicked += (_, _) => link.Text = open() ? Caption : "Couldn't open the reports folder";

        var row = layout.RowCount++;
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(link, 0, row);
        layout.SetColumnSpan(link, 2);
    }

    /// <summary>Records UI-thread errors, then shows the same dialog WinForms shows by default.</summary>
    public static void InstallUiHandler(LocalReports reports) =>
        Application.ThreadException += (_, e) =>
        {
            reports.WriteCrash(e.Exception, CrashSource.UiThread);
            using var dialog = new ThreadExceptionDialog(e.Exception);
            if (dialog.ShowDialog() == DialogResult.Abort)
            {
                Application.Exit();
                Environment.Exit(0);
            }
        };
}
