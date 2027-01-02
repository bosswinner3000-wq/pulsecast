using System.Drawing;
using System.Windows.Forms;
using PulseCast.App.Services;
using Xunit;

namespace PulseCast.App.Tests;

[Collection("PulseCastConfigFile")]
public class MainFormDualOutputTests
{
    [Fact]
    public void StreamSettings_ShowsAlsoSendTo_NotAProtocolClass()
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

                var alsoLabel = form.Controls.Find("alsoSendToLabel", true).OfType<Label>().FirstOrDefault();
                Assert.NotNull(alsoLabel);
                Assert.Contains("ALSO SEND TO", alsoLabel!.Text, StringComparison.OrdinalIgnoreCase);

                var alsoBox = form.Controls.Find("alsoSendToComboBox", true).OfType<ComboBox>().FirstOrDefault();
                Assert.NotNull(alsoBox);
                var items = alsoBox!.Items.Cast<object>().Select(o => o.ToString()).ToList();
                Assert.Equal(DualOutput.Off, items[0]);
                Assert.Contains(OutputDestination.Twitch, items);
                Assert.Contains(OutputDestination.CustomSrt, items);
                Assert.DoesNotContain(items, i => i is not null && i.Contains("Dual RTMP", StringComparison.OrdinalIgnoreCase));

                var primaryLane = form.Controls.Find("primaryLaneStatusLabel", true).OfType<Label>().FirstOrDefault();
                Assert.NotNull(primaryLane);
                Assert.Contains("Landscape", primaryLane!.Text, StringComparison.OrdinalIgnoreCase);

                alsoBox.SelectedItem = OutputDestination.YouTube;
                Application.DoEvents();

                var honesty = form.Controls.Find("alsoSendToHonestyLabel", true).OfType<Label>().FirstOrDefault();
                Assert.NotNull(honesty);
                Assert.True(honesty!.Visible);
                Assert.Contains("pending", honesty.Text, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("PulseCast Dev", honesty.Text, StringComparison.Ordinal);

                var alsoLane = form.Controls.Find("alsoLaneStatusLabel", true).OfType<Label>().FirstOrDefault();
                Assert.NotNull(alsoLane);
                Assert.True(alsoLane!.Visible);
                Assert.Contains("Vertical", alsoLane.Text, StringComparison.OrdinalIgnoreCase);

                var alsoUrl = form.Controls.Find("alsoServerUrlTextBox", true).OfType<TextBox>().Single();
                var alsoKey = form.Controls.Find("alsoStreamKeyTextBox", true).OfType<TextBox>().Single();
                Assert.True(alsoUrl.Visible);

                alsoBox.SelectedItem = OutputDestination.RecordToThisPc;
                Application.DoEvents();
                Assert.False(alsoUrl.Visible);
                Assert.False(alsoKey.Visible);
                Assert.True(alsoLane.Visible);
                Assert.Contains("vertical canvas", honesty.Text, StringComparison.OrdinalIgnoreCase);

                alsoBox.SelectedItem = OutputDestination.YouTube;
                Application.DoEvents();
                Assert.True(alsoUrl.Visible);
                Assert.Contains("pending", honesty.Text, StringComparison.OrdinalIgnoreCase);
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
        Assert.True(done.Wait(TimeSpan.FromSeconds(30)), "STA dual-output UI test timed out.");
        if (threadFault is not null)
        {
            throw threadFault;
        }
    }
}
