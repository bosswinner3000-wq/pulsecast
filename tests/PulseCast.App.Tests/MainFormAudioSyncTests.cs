using System.Drawing;
using System.Windows.Forms;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Milestone 4.2 UI: sync status + Advanced manual offset on the mixer strip.</summary>
[Collection("PulseCastConfigFile")]
public class MainFormAudioSyncTests
{
    [Fact]
    public void MixerStrip_ShowsSyncStatus_AndAdvancedManualOffset()
    {
        RunSta(() =>
        {
            using var form = ShowForm();

            var micSync = form.Controls.Find("micMixerSyncStatusLabel", true).FirstOrDefault() as Label;
            var deskSync = form.Controls.Find("desktopMixerSyncStatusLabel", true).FirstOrDefault() as Label;
            Assert.NotNull(micSync);
            Assert.NotNull(deskSync);
            Assert.Equal("Not measured yet", micSync!.Text);
            Assert.Equal("Not measured yet", deskSync!.Text);
            Assert.Equal(360, micSync.MaximumSize.Width);
            Assert.Equal(0, micSync.MaximumSize.Height);
            Assert.Contains("not wired", micSync.AccessibleDescription, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("Not measured yet", micSync.AccessibleDescription, StringComparison.OrdinalIgnoreCase);

            var advanced = form.Controls.Find("audioMixerAdvancedCheckBox", true).FirstOrDefault() as CheckBox;
            Assert.NotNull(advanced);
            Assert.False(advanced!.Checked);
            Assert.Equal("Advanced", advanced.Text);

            var advancedPanel = form.Controls.Find("audioMixerAdvancedPanel", true).FirstOrDefault();
            Assert.NotNull(advancedPanel);
            Assert.False(advancedPanel!.Visible);

            advanced.Checked = true;
            Application.DoEvents();
            Assert.True(advancedPanel.Visible);

            var micOffsetLabel = form.Controls.Find("micMixerSyncOffsetLabel", true).FirstOrDefault() as Label;
            var deskOffsetLabel = form.Controls.Find("desktopMixerSyncOffsetLabel", true).FirstOrDefault() as Label;
            Assert.NotNull(micOffsetLabel);
            Assert.NotNull(deskOffsetLabel);
            Assert.Contains("delay only", micOffsetLabel!.Text, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("delay only", deskOffsetLabel!.Text, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(360, micOffsetLabel.MaximumSize.Width);

            var micOffset = form.Controls.Find("micMixerSyncOffsetBox", true).FirstOrDefault() as NumericUpDown;
            var deskOffset = form.Controls.Find("desktopMixerSyncOffsetBox", true).FirstOrDefault() as NumericUpDown;
            Assert.NotNull(micOffset);
            Assert.NotNull(deskOffset);
            Assert.Contains("delay", micOffset!.AccessibleDescription, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("not hardware", micOffset.AccessibleDescription, StringComparison.OrdinalIgnoreCase);

            var honesty = form.Controls.Find("audioMixerHonestyLabel", true).FirstOrDefault() as Label;
            Assert.NotNull(honesty);
            Assert.Contains("VST", honesty!.Text, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("Not measured yet", honesty.Text, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("does not invent live drift", honesty.Text, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("can only delay", honesty.Text, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("headphones", honesty.Text, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(360, honesty.MaximumSize.Width);
            Assert.Equal(0, honesty.MaximumSize.Height);

            var noise = form.Controls.Find("micMixerNoiseCheckBox", true).FirstOrDefault() as CheckBox;
            Assert.NotNull(noise);
            Assert.Contains("mix path", noise!.AccessibleDescription, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("Off until asked", noise.AccessibleDescription, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Fact]
    public void MixerStrip_WritesThroughOffsetAndFilters_ToSharedMixer()
    {
        RunSta(() =>
        {
            using var form = ShowForm();
            var mixer = form.SessionService.Mixer;

            var advanced = form.Controls.Find("audioMixerAdvancedCheckBox", true).FirstOrDefault() as CheckBox;
            Assert.NotNull(advanced);
            advanced!.Checked = true;
            Application.DoEvents();

            var micOffset = form.Controls.Find("micMixerSyncOffsetBox", true).FirstOrDefault() as NumericUpDown;
            var deskOffset = form.Controls.Find("desktopMixerSyncOffsetBox", true).FirstOrDefault() as NumericUpDown;
            var micNoise = form.Controls.Find("micMixerNoiseCheckBox", true).FirstOrDefault() as CheckBox;
            var deskEq = form.Controls.Find("desktopMixerEqCheckBox", true).FirstOrDefault() as CheckBox;
            var micComp = form.Controls.Find("micMixerCompressorCheckBox", true).FirstOrDefault() as CheckBox;
            Assert.NotNull(micOffset);
            Assert.NotNull(deskOffset);
            Assert.NotNull(micNoise);
            Assert.NotNull(deskEq);
            Assert.NotNull(micComp);

            micOffset!.Value = 18;
            deskOffset!.Value = -7;
            micNoise!.Checked = true;
            deskEq!.Checked = true;
            micComp!.Checked = true;
            Application.DoEvents();

            Assert.Equal(18, mixer.Microphone.ManualSyncOffsetMs);
            Assert.Equal(-7, mixer.Desktop.ManualSyncOffsetMs);
            Assert.True(mixer.Microphone.NoiseReductionEnabled);
            Assert.True(mixer.Desktop.EqEnabled);
            Assert.True(mixer.Microphone.CompressorEnabled);
            Assert.Equal("Not measured yet", mixer.Microphone.SyncStatusPlain);

            var layout = form.Controls.Find("layoutComboBox", true).FirstOrDefault() as ComboBox;
            Assert.NotNull(layout);
            if (layout!.Items.Count > 1)
            {
                layout.SelectedIndex = layout.Items.Count - 1;
                Application.DoEvents();
            }

            Assert.Equal(18, mixer.Microphone.ManualSyncOffsetMs);
            Assert.True(mixer.Microphone.NoiseReductionEnabled);
            Assert.Equal(18, micOffset.Value);
        });
    }

    private static MainForm ShowForm()
    {
        Application.EnableVisualStyles();
        var form = new MainForm();
        form.SuppressFirstRunGuide = true;
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new Point(-4000, -4000);
        form.Show();
        form.PerformLayout();
        Application.DoEvents();
        return form;
    }

    private static void RunSta(Action body)
    {
        Exception? threadFault = null;
        var done = new ManualResetEventSlim(false);
        var thread = new Thread(() =>
        {
            try
            {
                body();
            }
            catch (Exception ex)
            {
                threadFault = ex;
            }
            finally
            {
                done.Set();
            }
        });

        thread.IsBackground = true;
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(done.Wait(TimeSpan.FromSeconds(30)), "STA audio sync UI test timed out.");
        if (threadFault is not null)
        {
            throw threadFault;
        }
    }
}
