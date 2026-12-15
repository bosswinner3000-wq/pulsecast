using System.Drawing;
using System.Windows.Forms;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Milestone 4.2 UI: sync status + Advanced manual offset on the mixer strip.</summary>
public class MainFormAudioSyncTests
{
    [Fact]
    public void MixerStrip_ShowsSyncStatus_AndAdvancedManualOffset()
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

                var micSync = form.Controls.Find("micMixerSyncStatusLabel", true).FirstOrDefault() as Label;
                var deskSync = form.Controls.Find("desktopMixerSyncStatusLabel", true).FirstOrDefault() as Label;
                Assert.NotNull(micSync);
                Assert.NotNull(deskSync);
                Assert.Equal("Not measured yet", micSync!.Text);
                Assert.Equal("Not measured yet", deskSync!.Text);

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

                Assert.NotNull(form.Controls.Find("micMixerSyncOffsetBox", true).FirstOrDefault());
                Assert.NotNull(form.Controls.Find("desktopMixerSyncOffsetBox", true).FirstOrDefault());

                var honesty = form.Controls.Find("audioMixerHonestyLabel", true).FirstOrDefault() as Label;
                Assert.NotNull(honesty);
                Assert.Contains("VST", honesty!.Text, StringComparison.OrdinalIgnoreCase);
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
        Assert.True(done.Wait(TimeSpan.FromSeconds(30)), "STA audio sync UI test timed out.");
        if (threadFault is not null)
        {
            throw threadFault;
        }
    }
}
