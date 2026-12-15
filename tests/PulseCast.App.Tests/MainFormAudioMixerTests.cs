using System.Drawing;
using System.Windows.Forms;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Milestone 4.1 UI: slim mixer strip with plain names, level, mute, filters.</summary>
public class MainFormAudioMixerTests
{
    [Fact]
    public void SettingsCard_ExposesAudioMixerStrip_WithPlainControls()
    {
        Exception? threadFault = null;
        var done = new ManualResetEventSlim(false);

        var thread = new Thread(() =>
        {
            try
            {
                Application.EnableVisualStyles();

                using var form = new MainForm();
                form.StartPosition = FormStartPosition.Manual;
                form.Location = new Point(-4000, -4000);
                form.Show();
                form.PerformLayout();
                Application.DoEvents();

                var strip = form.Controls.Find("audioMixerStripPanel", true).FirstOrDefault();
                Assert.NotNull(strip);

                var micName = form.Controls.Find("micMixerNameLabel", true).FirstOrDefault() as Label;
                var deskName = form.Controls.Find("desktopMixerNameLabel", true).FirstOrDefault() as Label;
                Assert.NotNull(micName);
                Assert.NotNull(deskName);
                Assert.Equal("Microphone", micName!.Text);
                Assert.Equal("Desktop audio", deskName!.Text);

                Assert.NotNull(form.Controls.Find("micMixerLevelBar", true).FirstOrDefault());
                Assert.NotNull(form.Controls.Find("micMixerMuteCheckBox", true).FirstOrDefault());
                Assert.NotNull(form.Controls.Find("micMixerMonitorCheckBox", true).FirstOrDefault());
                Assert.NotNull(form.Controls.Find("micMixerNoiseCheckBox", true).FirstOrDefault());
                Assert.NotNull(form.Controls.Find("micMixerEqCheckBox", true).FirstOrDefault());
                Assert.NotNull(form.Controls.Find("micMixerCompressorCheckBox", true).FirstOrDefault());

                var honesty = form.Controls.Find("audioMixerHonestyLabel", true).FirstOrDefault() as Label;
                Assert.NotNull(honesty);
                Assert.Contains("later", honesty!.Text, StringComparison.OrdinalIgnoreCase);

                var noise = form.Controls.Find("micMixerNoiseCheckBox", true).FirstOrDefault() as CheckBox;
                Assert.NotNull(noise);
                Assert.False(noise!.Checked);
                Assert.Equal("Reduce noise", noise.Text);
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

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(done.Wait(TimeSpan.FromSeconds(30)), "STA audio mixer UI test timed out.");
        if (threadFault is not null)
        {
            throw threadFault;
        }
    }
}
