using System.Drawing;
using System.Windows.Forms;
using PulseCast.App.Capture;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Milestone 4.1 UI: slim mixer strip with plain names, level, mute, filters.</summary>
[Collection("PulseCastConfigFile")]
public class MainFormAudioMixerTests
{
    [Fact]
    public void SettingsCard_ExposesAudioMixerStrip_WithPlainControls()
    {
        RunSta(() =>
        {
            using var form = ShowForm();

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
            Assert.NotNull(form.Controls.Find("desktopMixerLevelBar", true).FirstOrDefault());
            Assert.NotNull(form.Controls.Find("desktopMixerMuteCheckBox", true).FirstOrDefault());
            Assert.NotNull(form.Controls.Find("desktopMixerMonitorCheckBox", true).FirstOrDefault());
            Assert.NotNull(form.Controls.Find("micMixerMeter", true).FirstOrDefault());
            Assert.NotNull(form.Controls.Find("desktopMixerMeter", true).FirstOrDefault());

            var honesty = form.Controls.Find("audioMixerHonestyLabel", true).FirstOrDefault() as Label;
            Assert.NotNull(honesty);
            Assert.Contains("later", honesty!.Text, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("headphones", honesty.Text, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("different device", honesty.Text, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("zero", honesty.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("live speaker", honesty.Text, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(360, honesty.MaximumSize.Width);
            Assert.Equal(0, honesty.MaximumSize.Height);

            var monitor = form.Controls.Find("micMixerMonitorCheckBox", true).FirstOrDefault() as CheckBox;
            var deskMonitorLabel = form.Controls.Find("desktopMixerMonitorCheckBox", true).FirstOrDefault() as CheckBox;
            Assert.NotNull(monitor);
            Assert.NotNull(deskMonitorLabel);
            Assert.False(monitor!.Checked);
            Assert.Equal("Monitor", monitor.Text);
            Assert.Equal("Monitor", deskMonitorLabel!.Text);
            Assert.Contains("headphones", monitor.AccessibleDescription, StringComparison.OrdinalIgnoreCase);


            var meter = form.Controls.Find("micMixerMeter", true).FirstOrDefault() as ProgressBar;
            Assert.NotNull(meter);
            Assert.Equal(0, meter!.Value);
            Assert.Contains("zero", meter.AccessibleDescription, StringComparison.OrdinalIgnoreCase);

            var noise = form.Controls.Find("micMixerNoiseCheckBox", true).FirstOrDefault() as CheckBox;
            Assert.NotNull(noise);
            Assert.False(noise!.Checked);
            Assert.Equal("Reduce noise", noise.Text);
        });
    }

    [Fact]
    public void MixerControls_WriteThroughToSharedMixer_AndSurviveLayoutChange()
    {
        RunSta(() =>
        {
            using var form = ShowForm();
            var mixer = form.SessionService.Mixer;

            var micLevel = form.Controls.Find("micMixerLevelBar", true).FirstOrDefault() as TrackBar;
            var deskLevel = form.Controls.Find("desktopMixerLevelBar", true).FirstOrDefault() as TrackBar;
            var micMute = form.Controls.Find("micMixerMuteCheckBox", true).FirstOrDefault() as CheckBox;
            var deskMute = form.Controls.Find("desktopMixerMuteCheckBox", true).FirstOrDefault() as CheckBox;
            var micMonitor = form.Controls.Find("micMixerMonitorCheckBox", true).FirstOrDefault() as CheckBox;
            var deskMonitor = form.Controls.Find("desktopMixerMonitorCheckBox", true).FirstOrDefault() as CheckBox;
            Assert.NotNull(micLevel);
            Assert.NotNull(deskLevel);
            Assert.NotNull(micMute);
            Assert.NotNull(deskMute);
            Assert.NotNull(micMonitor);
            Assert.NotNull(deskMonitor);

            micLevel!.Value = 40;
            deskLevel!.Value = 70;
            micMute!.Checked = true;
            deskMute!.Checked = false;
            micMonitor!.Checked = true;
            deskMonitor!.Checked = true;
            Application.DoEvents();

            Assert.Equal(0.4f, mixer.Microphone.Level);
            Assert.Equal(0.7f, mixer.Desktop.Level);
            Assert.True(mixer.Microphone.IsMuted);
            Assert.False(mixer.Desktop.IsMuted);
            Assert.True(mixer.Microphone.MonitoringEnabled);
            Assert.True(mixer.Desktop.MonitoringEnabled);
            var monitorDevice = form.Controls.Find("audioMixerMonitorDeviceBox", true).FirstOrDefault() as ComboBox;
            Assert.NotNull(monitorDevice);
            Assert.Equal(HeadphoneMonitor.AutomaticDeviceName, monitorDevice!.SelectedItem?.ToString());
            Assert.Null(mixer.Monitor.DeviceId);
            Assert.Equal(mixer.Monitor.Status, form.Controls.Find("audioMixerMonitorStatusLabel", true).Single().Text);

            micMonitor.Checked = deskMonitor.Checked = false;
            mixer.Monitor.DeviceId = "missing-device";
            micMonitor.Checked = deskMonitor.Checked = true;
            Assert.Equal("missing-device", mixer.Monitor.DeviceId);
            Assert.Equal("missing-device", (monitorDevice.SelectedItem as MonitorDeviceChoice)?.Id);

            var layout = form.Controls.Find("layoutComboBox", true).FirstOrDefault() as ComboBox;
            Assert.NotNull(layout);
            if (layout!.Items.Count > 1)
            {
                layout.SelectedIndex = layout.Items.Count - 1;
                Application.DoEvents();
            }

            Assert.Equal(0.4f, mixer.Microphone.Level);
            Assert.Equal(0.7f, mixer.Desktop.Level);
            Assert.True(mixer.Microphone.IsMuted);
            Assert.True(mixer.Microphone.MonitoringEnabled);
            Assert.Equal(40, micLevel.Value);
            Assert.True(micMute.Checked);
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
        Assert.True(done.Wait(TimeSpan.FromSeconds(30)), "STA audio mixer UI test timed out.");
        if (threadFault is not null)
        {
            throw threadFault;
        }
    }
}
