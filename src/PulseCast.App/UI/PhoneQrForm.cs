namespace PulseCast.App.UI;

/// <summary>Shows the phone pairing QR code until the phone connects.</summary>
internal sealed class PhoneQrForm : Form
{
    private readonly Bitmap _image;
    private readonly Font _font = new(AppTheme.FontFamily, 10F);

    public PhoneQrForm(string key, byte[] png, string instructions, ThemeColors theme)
    {
        Key = key;
        using (var stream = new MemoryStream(png))
        using (var decoded = new Bitmap(stream))
        {
            _image = new Bitmap(decoded);
        }

        Name = "phoneQrForm";
        Text = "Connect your phone";
        Font = _font;
        AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        var layout = new TableLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            Padding = AppTheme.CardPadding
        };
        layout.Controls.Add(new PictureBox
        {
            Name = "phoneQrImage",
            Image = _image,
            Size = new Size(260, 260),
            SizeMode = PictureBoxSizeMode.Zoom,
            Anchor = AnchorStyles.None,
            AccessibleName = "QR code for connecting your phone",
            AccessibleDescription = "Scan with your phone's camera, or type the address and code below."
        });
        layout.Controls.Add(new Label
        {
            Text = instructions,
            AutoSize = true,
            MaximumSize = new Size(340, 0),
            Margin = new Padding(0, AppTheme.SpaceMd, 0, AppTheme.SpaceMd)
        });
        var close = new Button
        {
            Text = "Cancel",
            Tag = "secondary",
            AutoSize = true,
            MinimumSize = AppTheme.SecondaryButtonMinSize,
            Anchor = AnchorStyles.Right,
            AccessibleName = "Cancel phone pairing"
        };
        close.Click += (_, _) => Close();
        layout.Controls.Add(close);
        CancelButton = close;
        Controls.Add(layout);
        AppTheme.ApplyForm(this, theme);
    }

    public string Key { get; }

    public bool Dismissed { get; private set; }

    public void Dismiss()
    {
        Dismissed = true;
        Close();
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            _image.Dispose();
            _font.Dispose();
        }
    }
}
