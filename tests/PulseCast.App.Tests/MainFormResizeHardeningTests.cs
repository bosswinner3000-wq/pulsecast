using System.Drawing;
using System.Windows.Forms;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>
/// Milestone 5.5: Pick + Go live remain reachable on short laptop working areas.
/// </summary>
[Collection("PulseCastConfigFile")]
public class MainFormResizeHardeningTests
{
    [Theory]
    [InlineData(1280, 720)]
    [InlineData(880, 640)]
    public void PickAndGoLive_RemainReachable_AtShortWindowSizes(int width, int height)
    {
        RunSta(() =>
        {
            using var form = CreateForm(new Size(width, height));

            var pick = Assert.IsType<Button>(form.Controls.Find("pickCaptureSourceButton", true)[0]);
            var start = Assert.IsType<Button>(form.Controls.Find("startStreamButton", true)[0]);
            var stop = Assert.IsType<Button>(form.Controls.Find("stopStreamButton", true)[0]);

            var settingsCard = pick.Parent?.Parent as Panel;
            Assert.NotNull(settingsCard);
            Assert.True(settingsCard!.AutoScroll);

            var pickInCard = settingsCard.RectangleToClient(pick.RectangleToScreen(pick.ClientRectangle));
            Assert.True(
                pickInCard.Top >= 0 && pickInCard.Bottom <= settingsCard.ClientSize.Height,
                $"Pick not visible at {width}x{height}: pickInCard={pickInCard}, client={settingsCard.ClientSize}");

            var sessionCard = start.Parent?.Parent?.Parent as Panel;
            Assert.NotNull(sessionCard);
            Assert.True(sessionCard!.AutoScroll);

            var startInCard = sessionCard.RectangleToClient(start.RectangleToScreen(start.ClientRectangle));
            var stopInCard = sessionCard.RectangleToClient(stop.RectangleToScreen(stop.ClientRectangle));
            Assert.True(
                startInCard.Top >= 0 && startInCard.Bottom <= sessionCard.ClientSize.Height,
                $"Go live not visible at {width}x{height}: startInCard={startInCard}, client={sessionCard.ClientSize}");
            Assert.True(
                stopInCard.Top >= 0 && stopInCard.Bottom <= sessionCard.ClientSize.Height,
                $"Stop not visible at {width}x{height}: stopInCard={stopInCard}, client={sessionCard.ClientSize}");

            var preview = form.Controls.Find("mainPreviewCard", true).FirstOrDefault();
            var workspace = form.Controls.Find("mainWorkspace", true).FirstOrDefault();
            Assert.NotNull(preview);
            Assert.NotNull(workspace);
            Assert.True(
                preview!.Height > workspace!.Height,
                $"Preview must still dominate at {width}x{height}: preview={preview.Height}, workspace={workspace.Height}");

            var layoutBox = Assert.IsType<ComboBox>(form.Controls.Find("layoutComboBox", true)[0]);
            Assert.True(layoutBox.Visible && layoutBox.Width > 0, $"Layout switcher missing at {width}x{height}");
        });
    }

    [Fact]
    public void ActivityStrip_IsSingleDenseRow()
    {
        RunSta(() =>
        {
            using var form = CreateForm(new Size(1100, 760));
            var card = Assert.IsType<Panel>(form.Controls.Find("activityCard", true)[0]);
            var title = form.Controls.Find("activitySectionTitle", true)[0];
            var activity = form.Controls.Find("activityLabel", true)[0];
            var strip = Assert.IsType<TableLayoutPanel>(title.Parent);
            Assert.Same(strip, activity.Parent);
            Assert.Equal(0, strip.GetColumn(title));
            Assert.Equal(0, strip.GetRow(title));
            Assert.Equal(1, strip.GetColumn(activity));
            Assert.Equal(0, strip.GetRow(activity));
            Assert.True(card.Padding.Top <= 12);
            Assert.True(card.Height < form.ClientSize.Height * 0.20);
        });
    }

    private static MainForm CreateForm(Size size)
    {
        Application.EnableVisualStyles();
        var form = new MainForm
        {
            SuppressFirstRunGuide = true,
            StartPosition = FormStartPosition.Manual,
            Location = new Point(-4000, -4000),
            WindowState = FormWindowState.Normal,
            Size = size
        };
        form.Show();
        form.PerformLayout();
        Application.DoEvents();
        Application.DoEvents();
        return form;
    }

    private static void RunSta(Action action)
    {
        Exception? threadFault = null;
        var done = new ManualResetEventSlim(false);
        var thread = new Thread(() =>
        {
            try
            {
                action();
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
        Assert.True(done.Wait(TimeSpan.FromSeconds(45)), "STA resize hardening test timed out.");
        if (threadFault is not null)
        {
            throw threadFault;
        }
    }
}
