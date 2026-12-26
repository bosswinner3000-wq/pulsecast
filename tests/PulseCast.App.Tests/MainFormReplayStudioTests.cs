using System.Drawing;
using System.Windows.Forms;
using PulseCast.App.Services;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Milestone 5.3 UI: replay, virtual cam, optional studio, Advanced hotkeys.</summary>
public class MainFormReplayStudioTests
{
    [Fact]
    public void Advanced_HidesReplayVirtualCamStudioHotkeys_UntilOpened()
    {
        Exception? threadFault = null;
        var done = new ManualResetEventSlim(false);

        var thread = new Thread(() =>
        {
            try
            {
                Application.EnableVisualStyles();
                using var form = new MainForm();
                form.SuppressFirstRunGuide = true;
                form.StartPosition = FormStartPosition.Manual;
                form.Location = new Point(-4000, -4000);
                form.Show();
                form.PerformLayout();
                Application.DoEvents();

                var advanced = form.Controls.Find("advancedSettingsCheckBox", true).OfType<CheckBox>().FirstOrDefault();
                Assert.NotNull(advanced);
                Assert.False(advanced!.Checked);
                Assert.Equal("Advanced", advanced.Text);

                var panel = form.Controls.Find("settingsAdvancedPanel", true).FirstOrDefault();
                Assert.NotNull(panel);
                Assert.False(panel!.Visible);

                var replay = form.Controls.Find("replayBufferCheckBox", true).OfType<CheckBox>().FirstOrDefault();
                Assert.NotNull(replay);
                Assert.False(replay!.Checked);
                Assert.Contains("Replay", replay.Text, StringComparison.OrdinalIgnoreCase);

                var virtualCam = form.Controls.Find("virtualCameraCheckBox", true).OfType<CheckBox>().FirstOrDefault();
                Assert.NotNull(virtualCam);
                Assert.False(virtualCam!.Checked);
                Assert.Contains("Virtual camera", virtualCam.Text, StringComparison.OrdinalIgnoreCase);

                var studio = form.Controls.Find("studioModeToggle", true).OfType<CheckBox>().FirstOrDefault();
                Assert.NotNull(studio);
                Assert.False(studio!.Checked);
                Assert.Contains("Studio", studio.Text, StringComparison.OrdinalIgnoreCase);

                // Studio is optional Advanced — not the default preview window chrome.
                var availability = form.Controls.Find("previewAvailabilityLabel", true).OfType<Label>().FirstOrDefault();
                Assert.NotNull(availability);
                Assert.DoesNotContain("studio", availability!.Text, StringComparison.OrdinalIgnoreCase);

                advanced.Checked = true;
                Application.DoEvents();
                Assert.True(panel.Visible);

                Assert.NotNull(form.Controls.Find("hotkeyGoLiveTextBox", true).FirstOrDefault());
                Assert.NotNull(form.Controls.Find("hotkeyStopTextBox", true).FirstOrDefault());
                Assert.NotNull(form.Controls.Find("hotkeyMuteTextBox", true).FirstOrDefault());
                Assert.NotNull(form.Controls.Find("hotkeyLayoutSwitchTextBox", true).FirstOrDefault());

                var transition = form.Controls.Find("studioTransitionComboBox", true).OfType<ComboBox>().FirstOrDefault();
                Assert.NotNull(transition);
                Assert.Contains(transition!.Items.Cast<object>().Select(o => o.ToString()), t => t == "Cut");
                Assert.Contains(transition.Items.Cast<object>().Select(o => o.ToString()), t => t == "Fade");

                var honesty = form.Controls.Find("replayStudioHonestyLabel", true).OfType<Label>().FirstOrDefault();
                Assert.NotNull(honesty);
                Assert.Contains("virtual", honesty!.Text, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("soak", honesty.Text, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("not claimed proven green", honesty.Text, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("PulseCast Dev", honesty.Text, StringComparison.Ordinal);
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
        Assert.True(done.Wait(TimeSpan.FromSeconds(30)), "STA replay/studio UI test timed out.");
        if (threadFault is not null)
        {
            throw threadFault;
        }
    }

    [Fact]
    public void Hotkeys_DispatchMuteAndLayoutFromAdvancedBindings()
    {
        Exception? threadFault = null;
        var done = new ManualResetEventSlim(false);

        var thread = new Thread(() =>
        {
            try
            {
                Application.EnableVisualStyles();
                using var form = new MainForm();
                form.SuppressFirstRunGuide = true;
                form.StartPosition = FormStartPosition.Manual;
                form.Location = new Point(-4000, -4000);
                form.Show();
                form.PerformLayout();
                Application.DoEvents();

                var advanced = form.Controls.Find("advancedSettingsCheckBox", true).OfType<CheckBox>().First();
                advanced.Checked = true;
                Application.DoEvents();

                // Default F8 mute / F7 layout — ProcessCmdKey path.
                Assert.True(form.ProcessHotkeyForTests(Keys.F8, Keys.None));
                Application.DoEvents();
                var micMute = form.Controls.Find("micMixerMuteCheckBox", true).OfType<CheckBox>().FirstOrDefault();
                Assert.NotNull(micMute);
                Assert.True(micMute!.Checked);

                var hotkeyBox = form.Controls.Find("hotkeyMuteTextBox", true).OfType<TextBox>().First();
                hotkeyBox.Focus();
                Application.DoEvents();
                Assert.True(StudioHotkeys.IsTypingTarget(hotkeyBox));
                var muteWhileTyping = micMute.Checked;
                Assert.False(form.ProcessCmdKeyForTests(Keys.F8));
                Application.DoEvents();
                Assert.Equal(muteWhileTyping, micMute.Checked);

                var layout = form.Controls.Find("layoutComboBox", true).OfType<ComboBox>().FirstOrDefault();
                Assert.NotNull(layout);
                var before = layout!.SelectedIndex;
                Assert.True(form.ProcessHotkeyForTests(Keys.F7, Keys.None));
                Application.DoEvents();
                Assert.NotEqual(before, layout.SelectedIndex);

                Assert.True(StudioHotkeys.ConfiguredInAdvanced);
                Assert.False(StudioMode.IsDefaultWindow);
                Assert.False(ReplayBuffer.IsEnabledByDefault);
                Assert.False(VirtualCameraOutput.IsEnabledByDefault);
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
        Assert.True(done.Wait(TimeSpan.FromSeconds(30)), "STA hotkey dispatch test timed out.");
        if (threadFault is not null)
        {
            throw threadFault;
        }
    }
}
