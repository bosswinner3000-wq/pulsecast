using System.Drawing;
using System.Windows.Forms;
using PulseCast.App.Services;

namespace PulseCast.App.UI;

/// <summary>Shows <see cref="ThirdPartyLicenses"/> notices.</summary>
public sealed class LicensesForm : Form
{
    public LicensesForm(ThirdPartyLicenseCatalog catalog, bool lightTheme)
    {
        Text = ThirdPartyLicenses.Title;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(760, 520);
        MinimumSize = new Size(520, 360);
        MinimizeBox = false;
        ShowInTaskbar = false;
        Font = new Font(AppTheme.FontFamily, 9F, FontStyle.Regular, GraphicsUnit.Point);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 4, Padding = new Padding(12) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30F));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 70F));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        // A read-only box lets people copy the source link.
        var summary = new TextBox
        {
            Name = "licensesSummaryTextBox", Text = catalog.Summary, ReadOnly = true, Multiline = true,
            Dock = DockStyle.Fill, Height = 64, ScrollBars = ScrollBars.Vertical, TabIndex = 0,
            AccessibleName = "About these licenses"
        };
        var list = new ListBox
        {
            Name = "licensesListBox", Dock = DockStyle.Fill, IntegralHeight = false, TabIndex = 1,
            AccessibleName = "Components"
        };
        var text = new TextBox
        {
            Name = "licenseTextBox", ReadOnly = true, Multiline = true, Dock = DockStyle.Fill,
            ScrollBars = ScrollBars.Vertical, MaxLength = 0, TabIndex = 2, AccessibleName = "License text"
        };
        var close = new Button
        {
            Name = "closeLicensesButton", Text = "Close", DialogResult = DialogResult.Cancel, AutoSize = true,
            MinimumSize = AppTheme.SecondaryButtonMinSize, Anchor = AnchorStyles.Right, TabIndex = 3, Tag = "secondary"
        };

        foreach (var notice in catalog.Notices)
        {
            list.Items.Add(notice.Title);
        }

        list.SelectedIndexChanged += (_, _) =>
        {
            text.Text = list.SelectedIndex < 0 ? "" : catalog.Notices[list.SelectedIndex].DisplayText.Replace("\n", "\r\n");
        };
        if (list.Items.Count > 0)
        {
            list.SelectedIndex = 0;
        }

        var header = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Dock = DockStyle.Fill };
        header.Controls.Add(new BrandLogoBox(32) { Name = "licensesLogo", Anchor = AnchorStyles.Left });
        header.Controls.Add(new Label
        {
            Text = "PulseCast " + ThirdPartyLicenses.Title.ToLowerInvariant(), AutoSize = true, Anchor = AnchorStyles.Left,
            Font = new Font(AppTheme.FontFamily, 11F, FontStyle.Bold, GraphicsUnit.Point), Tag = "accent"
        });
        layout.Controls.Add(header, 0, 0);
        layout.SetColumnSpan(header, 2);
        layout.Controls.Add(summary, 0, 1);
        layout.SetColumnSpan(summary, 2);
        layout.Controls.Add(list, 0, 2);
        layout.Controls.Add(text, 1, 2);
        layout.Controls.Add(close, 1, 3);
        Controls.Add(layout);
        CancelButton = close;
        AppTheme.ApplyForm(this, AppTheme.Current(lightTheme));
    }
}
