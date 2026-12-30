using System.Drawing;
using System.Windows.Forms;
using Xunit;

namespace PulseCast.App.Tests;

public class FirstRunGuideFormTests
{
    [Fact]
    public void StepLabels_ExposeLiveText_NotFixedAccessibleNames()
    {
        RunSta(() =>
        {
            using var form = new FirstRunGuideForm
            {
                StartPosition = FormStartPosition.Manual,
                Location = new Point(-4000, -4000)
            };
            form.Show();
            Application.DoEvents();

            var step = form.Controls.OfType<Label>().First(l => l.Text.StartsWith("1 ·", StringComparison.Ordinal));
            var body = form.Controls.OfType<Label>().First(l => l.Text.Contains("streams what you pick", StringComparison.OrdinalIgnoreCase));
            Assert.True(string.IsNullOrEmpty(step.AccessibleName));
            Assert.True(string.IsNullOrEmpty(body.AccessibleName));
            Assert.Equal("1 · Your screen", step.Text);

            var primary = form.Controls.OfType<Button>().First(b => b.AccessibleName == "Continue first-run setup");
            var skip = form.Controls.OfType<Button>().First(b => b.AccessibleName == "Skip first-run guide");
            Assert.Equal(PulseCast.App.UI.AppTheme.Dark.Accent, primary.BackColor);
            Assert.Equal(PulseCast.App.UI.AppTheme.Dark.Elevated, skip.BackColor);
            Assert.Equal(PulseCast.App.UI.AppTheme.Dark.Background, form.BackColor);
        });
    }

    [Fact]
    public void LightTheme_AppliesAppThemeToDialogControls()
    {
        RunSta(() =>
        {
            using var form = new FirstRunGuideForm(lightTheme: true)
            {
                StartPosition = FormStartPosition.Manual,
                Location = new Point(-4000, -4000)
            };
            form.Show();
            Application.DoEvents();

            var primary = form.Controls.OfType<Button>().First(b => b.AccessibleName == "Continue first-run setup");
            Assert.Equal(PulseCast.App.UI.AppTheme.Light.Background, form.BackColor);
            Assert.Equal(PulseCast.App.UI.AppTheme.Light.Accent, primary.BackColor);
            Assert.Equal("Skip first-run guide", form.CancelButton is Button cancel ? cancel.AccessibleName : null);
        });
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
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(done.Wait(TimeSpan.FromSeconds(60)), "STA first-run test timed out.");
        if (threadFault is not null)
        {
            throw threadFault;
        }
    }
}
