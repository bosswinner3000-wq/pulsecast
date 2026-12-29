using System.Drawing;
using System.Windows.Forms;
using PulseCast.App.Capture.Wasapi;
using PulseCast.App.Services;

namespace PulseCast.App;

/// <summary>
/// Short first-run guide: Your screen → Your mic → Platform → Go live.
/// Skipping still leaves a clear Go live path on the main window.
/// </summary>
public sealed class FirstRunGuideForm : Form
{
    private readonly ComboBox _micBox = new();
    private readonly ComboBox _platformBox = new();
    private readonly Label _stepLabel = new();
    private readonly Label _bodyLabel = new();
    private readonly Button _primaryButton = new();
    private readonly Button _skipButton = new();
    private int _step;

    public string? SelectedMicrophoneId { get; private set; }
    public string SelectedPlatform { get; private set; } = StreamingPlatform.LocalTest;
    public string? SuggestedServerUrl { get; private set; }
    public bool RequestPickScreen { get; private set; }
    public bool Completed { get; private set; }

    public FirstRunGuideForm()
    {
        Text = "PulseCast — first run";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(520, 360);
        MinimumSize = new Size(480, 340);
        BackColor = Color.FromArgb(17, 24, 31);
        ForeColor = Color.FromArgb(235, 242, 246);
        Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
        KeyPreview = true;

        _stepLabel.AutoSize = false;
        _stepLabel.Location = new Point(24, 20);
        _stepLabel.Size = new Size(470, 28);
        _stepLabel.Font = new Font("Segoe UI", 11F, FontStyle.Bold, GraphicsUnit.Point);
        _stepLabel.ForeColor = Color.FromArgb(51, 211, 192);
        // Leave AccessibleName unset so screen readers hear the live step title Text.

        _bodyLabel.AutoSize = false;
        _bodyLabel.Location = new Point(24, 56);
        _bodyLabel.Size = new Size(470, 88);
        _bodyLabel.ForeColor = Color.FromArgb(157, 174, 185);
        // Leave AccessibleName unset so screen readers hear the live instructions Text.

        _micBox.DropDownStyle = ComboBoxStyle.DropDownList;
        _micBox.Location = new Point(24, 140);
        _micBox.Size = new Size(470, 28);
        _micBox.Visible = false;
        _micBox.FlatStyle = FlatStyle.Flat;
        _micBox.BackColor = Color.FromArgb(15, 23, 30);
        _micBox.ForeColor = Color.FromArgb(235, 242, 246);
        _micBox.AccessibleName = "Microphone";
        _micBox.TabIndex = 0;
        PopulateMics();

        _platformBox.DropDownStyle = ComboBoxStyle.DropDownList;
        _platformBox.Location = new Point(24, 140);
        _platformBox.Size = new Size(470, 28);
        _platformBox.Visible = false;
        _platformBox.FlatStyle = FlatStyle.Flat;
        _platformBox.BackColor = Color.FromArgb(15, 23, 30);
        _platformBox.ForeColor = Color.FromArgb(235, 242, 246);
        _platformBox.AccessibleName = "Destination";
        _platformBox.TabIndex = 0;
        _platformBox.Items.AddRange(StreamingPlatform.All.Cast<object>().ToArray());
        _platformBox.SelectedItem = StreamingPlatform.LocalTest;

        _primaryButton.Text = "Next";
        _primaryButton.Location = new Point(280, 300);
        _primaryButton.Size = new Size(100, 36);
        _primaryButton.FlatStyle = FlatStyle.Flat;
        _primaryButton.BackColor = Color.FromArgb(51, 211, 192);
        _primaryButton.ForeColor = Color.FromArgb(8, 34, 35);
        _primaryButton.FlatAppearance.BorderSize = 0;
        _primaryButton.AccessibleName = "Continue first-run setup";
        _primaryButton.TabIndex = 1;
        _primaryButton.Click += (_, _) => OnPrimary();

        _skipButton.Text = "Skip guide";
        _skipButton.Location = new Point(160, 300);
        _skipButton.Size = new Size(100, 36);
        _skipButton.FlatStyle = FlatStyle.Flat;
        _skipButton.BackColor = Color.FromArgb(33, 46, 57);
        _skipButton.ForeColor = Color.FromArgb(235, 242, 246);
        _skipButton.AccessibleName = "Skip first-run guide";
        _skipButton.TabIndex = 2;
        _skipButton.Click += (_, _) =>
        {
            Completed = false;
            DialogResult = DialogResult.Cancel;
            Close();
        };

        Controls.Add(_stepLabel);
        Controls.Add(_bodyLabel);
        Controls.Add(_micBox);
        Controls.Add(_platformBox);
        Controls.Add(_skipButton);
        Controls.Add(_primaryButton);
        AcceptButton = _primaryButton;
        CancelButton = _skipButton;
        ShowStep(0);
    }

    private void PopulateMics()
    {
        _micBox.Items.Clear();
        _micBox.Items.Add(new MicItem(WasapiEndpointEnumerator.DefaultMicrophoneId, "Default microphone"));
        try
        {
            foreach (var mic in WasapiEndpointEnumerator.EnumerateMicrophones())
            {
                _micBox.Items.Add(new MicItem(mic.Id, mic.IsDefault ? $"{mic.Name} (default)" : mic.Name));
            }
        }
        catch
        {
            // Defaults only.
        }

        _micBox.SelectedIndex = 0;
    }

    private void ShowStep(int step)
    {
        _step = step;
        _micBox.Visible = step == 1;
        _platformBox.Visible = step == 2;
        switch (step)
        {
            case 0:
                _stepLabel.Text = "1 · Your screen";
                _bodyLabel.Text =
                    "PulseCast streams what you pick: a display or a window.\r\n" +
                    "Next opens the Windows picker. Cancel is fine — you can pick later.";
                _primaryButton.Text = "Pick screen";
                break;
            case 1:
                _stepLabel.Text = "2 · Your mic";
                _bodyLabel.Text =
                    "Choose the microphone viewers will hear. Desktop audio stays on by default.";
                _primaryButton.Text = "Next";
                break;
            case 2:
                _stepLabel.Text = "3 · Platform";
                _bodyLabel.Text =
                    "Pick where you go live. Advanced can still edit the raw server URL.";
                _primaryButton.Text = "Next";
                break;
            default:
                _stepLabel.Text = "4 · Go live";
                _bodyLabel.Text =
                    "Paste your stream key on the main window, then press Go live.\r\n" +
                    "The key stays off disk unless you turn on Save key for reuse.\r\n" +
                    "Video quality and Auto encoder are already set.";
                _primaryButton.Text = "Open main window";
                break;
        }
    }

    private void OnPrimary()
    {
        switch (_step)
        {
            case 0:
                RequestPickScreen = true;
                ShowStep(1);
                break;
            case 1:
                if (_micBox.SelectedItem is MicItem mic)
                {
                    SelectedMicrophoneId = mic.Id;
                }

                ShowStep(2);
                break;
            case 2:
                SelectedPlatform = _platformBox.SelectedItem?.ToString() ?? StreamingPlatform.Custom;
                SuggestedServerUrl = StreamingPlatform.SuggestedServerUrl(SelectedPlatform);
                ShowStep(3);
                break;
            default:
                Completed = true;
                DialogResult = DialogResult.OK;
                Close();
                break;
        }
    }

    private sealed record MicItem(string Id, string Label)
    {
        public override string ToString() => Label;
    }
}
