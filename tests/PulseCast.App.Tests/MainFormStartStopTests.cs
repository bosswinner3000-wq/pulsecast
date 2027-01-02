using System.Diagnostics;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using PulseCast.App.Services;
using PulseCast.App.Tests.Fakes;
using Xunit;

namespace PulseCast.App.Tests;

[Collection("PulseCastConfigFile")]
public class MainFormStartStopTests
{
    [Fact]
    public void StartAndStopButtons_RunTheSessionThroughTheController()
    {
        StreamKeyStore.ResetForTests();
        File.Delete(ConfigurationService.ConfigFilePath);
        var service = MockHardwareHarness.CreateIdleService(MockHardwareHarness.CreateStubFfmpeg(out var dir));
        service.EncoderProbe = new FfmpegProbe(new FakeFfmpegProbeRunner(["libx264"]));
        Exception? fault = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var form = new MainForm(service)
                {
                    SuppressFirstRunGuide = true,
                    StartPosition = FormStartPosition.Manual,
                    Location = new Point(-4000, -4000)
                };
                form.Show();
                Application.DoEvents();
                // DoEvents drops the UI context that Application.Run keeps, which would move
                // start and stop continuations onto the thread pool.
                WindowsFormsSynchronizationContext.AutoInstall = false;
                SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
                var session = (StreamSessionController)typeof(MainForm)
                    .GetField("_session", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(form)!;
                T Find<T>(string name) where T : Control => (T)form.Controls.Find(name, true)[0];

                Find<ComboBox>("destinationComboBox").SelectedItem = OutputDestination.LocalTest;
                Find<TextBox>("serverUrlTextBox").Text = "rtmp://localhost/live";
                Find<TextBox>("streamKeyTextBox").Text = "start-stop-dummy";
                Find<ComboBox>("inputKindComboBox").SelectedIndex = 0;
                var start = Find<Button>("startStreamButton");
                var stop = Find<Button>("stopStreamButton");
                var status = Find<Label>("sessionStatusLabel");
                var activity = Find<Label>("activityLabel");

                start.PerformClick();
                Pump(() => activity.Text.StartsWith("Launch args:", StringComparison.Ordinal), status);
                Assert.StartsWith("Running", status.Text);
                Assert.False(start.Enabled);
                Assert.True(stop.Enabled);
                Assert.False(Find<TextBox>("serverUrlTextBox").Enabled);
                Assert.True(ConfigurationService.Load().FirstRunCompleted);

                stop.PerformClick();
                // "Stopped" can arrive before the start call unwinds, so wait for the final "Ready".
                Pump(() => session.StopInFlight.IsCompleted && start.Enabled && status.Text == "Ready", status);
                Assert.False(stop.Enabled);
                Assert.True(Find<TextBox>("serverUrlTextBox").Enabled);

                start.PerformClick();
                Pump(() => !session.StartRequested && activity.Text.StartsWith("Launch args:", StringComparison.Ordinal)
                    && status.Text.StartsWith("Running", StringComparison.Ordinal), status);
                Find<Button>("privacyOffButton").PerformClick();
                Assert.True(service.Preview.IsPrivacyCoverVisible);
                Pump(() => session.StopInFlight.IsCompleted && start.Enabled
                    && status.Text.StartsWith("Stream ended", StringComparison.Ordinal), status);
                Assert.False(stop.Enabled);
                Assert.Equal(StreamStatus.Stopped, service.Status);
                Assert.True(service.Preview.IsPrivacyCoverVisible);
            }
            catch (Exception ex)
            {
                fault = ex;
            }
            finally
            {
                WindowsFormsSynchronizationContext.AutoInstall = true;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        try
        {
            Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "STA start/stop test timed out.");
            Assert.Null(fault);
        }
        finally
        {
            StreamKeyStore.ResetForTests();
            File.Delete(ConfigurationService.ConfigFilePath);
            MockHardwareHarness.DeleteQuietly(dir);
        }
    }

    private static void Pump(Func<bool> done, Label status)
    {
        var clock = Stopwatch.StartNew();
        while (!done())
        {
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), "Timed out. Status: " + status.Text);
            Application.DoEvents();
            Thread.Sleep(10);
        }
    }
}
