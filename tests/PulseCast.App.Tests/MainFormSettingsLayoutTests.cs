using System.Drawing;
using System.Windows.Forms;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>
/// Regression: on short laptop working areas (e.g. 1280×720), STREAM SETTINGS clipped
/// Pick display / window below Capture source because the card had no AutoScroll and
/// root percent rows starved workspace height.
/// </summary>
[Collection("PulseCastConfigFile")]
public class MainFormSettingsLayoutTests
{
    [Fact]
    public void PickDisplayButton_CanBeScrolledIntoView_At1280x720()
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
                form.WindowState = FormWindowState.Normal;
                form.Size = new Size(1280, 720);
                form.Show();
                form.PerformLayout();
                Application.DoEvents();
                // Shown handler nudges AutoScroll so Pick is visible on first paint.
                Application.DoEvents();

                var pick = form.Controls.Find("pickCaptureSourceButton", true).FirstOrDefault() as Button;
                Assert.NotNull(pick);
                Assert.Equal("Pick display / window", pick!.Text);

                var settingsCard = FindSettingsCard(pick);
                Assert.NotNull(settingsCard);
                Assert.True(
                    settingsCard!.AutoScroll,
                    "STREAM SETTINGS card must AutoScroll so Pick/Privacy/audio remain reachable when workspace height is short.");

                var pickInCard = settingsCard.RectangleToClient(pick.RectangleToScreen(pick.ClientRectangle));
                Assert.True(
                    pickInCard.Top >= 0 && pickInCard.Bottom <= settingsCard.ClientSize.Height,
                    $"Pick button not visible in settings card after Shown: pickInCard={pickInCard}, client={settingsCard.ClientSize}");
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
        Assert.True(done.Wait(TimeSpan.FromSeconds(30)), "STA layout test timed out.");
        if (threadFault is not null)
        {
            throw threadFault;
        }
    }

    private static Panel? FindSettingsCard(Control pick)
    {
        // Settings TableLayoutPanel is the direct parent; its parent is CreateCardPanel().
        return pick.Parent?.Parent as Panel;
    }
}
