using System.Drawing;
using System.Windows.Forms;
using PulseCast.App.Services;
using Xunit;

namespace PulseCast.App.Tests;

[Collection("PulseCastConfigFile")]
public class MainFormMoreOutputsTests
{
    [Fact]
    public void SessionCard_ShowsGoLive_SaveACopyBeside_AndDestinationFirst()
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

                var goLive = form.Controls.Find("startStreamButton", true).OfType<Button>().FirstOrDefault();
                Assert.NotNull(goLive);
                Assert.Equal("Go live", goLive!.Text);
                Assert.Equal("Go live", goLive.AccessibleName);

                var saveCopy = form.Controls.Find("saveACopyCheckBox", true).OfType<CheckBox>().FirstOrDefault();
                Assert.NotNull(saveCopy);
                Assert.Equal("Save a copy", saveCopy!.Text);

                // Beside Go live: same parent flow row.
                Assert.Same(goLive.Parent, saveCopy.Parent);

                var destination = form.Controls.Find("destinationComboBox", true).OfType<ComboBox>().FirstOrDefault();
                Assert.NotNull(destination);
                Assert.Contains(OutputDestination.RecordToThisPc, destination!.Items.Cast<object>().Select(o => o.ToString()));
                Assert.Contains(OutputDestination.CustomSrt, destination.Items.Cast<object>().Select(o => o.ToString()));
                Assert.Contains(OutputDestination.CustomWhip, destination.Items.Cast<object>().Select(o => o.ToString()));

                var destinationLabel = form.Controls.Find("destinationLabel", true).OfType<Label>().FirstOrDefault();
                Assert.NotNull(destinationLabel);
                Assert.Equal("Destination", destinationLabel!.Text);

                var urlLabel = form.Controls.Find("serverUrlLabel", true).OfType<Label>().FirstOrDefault();
                Assert.NotNull(urlLabel);
                // Protocol is secondary — not the primary STREAM SETTINGS headline choice.
                Assert.DoesNotContain("RTMP / RTMPS URL", urlLabel!.Text, StringComparison.Ordinal);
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
        Assert.True(done.Wait(TimeSpan.FromSeconds(30)), "STA more-outputs UI test timed out.");
        if (threadFault is not null)
        {
            throw threadFault;
        }
    }
}
