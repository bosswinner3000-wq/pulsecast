using System.Drawing;
using System.Text.Json;
using System.Windows.Forms;
using PulseCast.App.Capture.Phone;
using PulseCast.App.Services;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Milestone 5.4 UI: PulseCast Remote pairing + local control surface on the PC.</summary>
[Collection("PulseCastConfigFile")]
public class MainFormRemoteTests
{
    [Fact]
    public void SettingsCard_ExposesPulseCastRemote_WithHonesty()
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

                var remote = form.Controls.Find("pulseCastRemoteButton", true).FirstOrDefault() as Button;
                var pairing = form.Controls.Find("remotePairingLabel", true).FirstOrDefault() as Label;
                Assert.NotNull(remote);
                Assert.Equal("PulseCast Remote", remote!.Text);
                Assert.NotNull(pairing);
                Assert.Contains("local network", pairing!.Text, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("separate product", pairing.Text, StringComparison.OrdinalIgnoreCase);
                Assert.Null(form.LanServerForTests);
                Assert.Null(form.LanRouterForTests);

                remote.PerformClick();
                Application.DoEvents();

                Assert.Contains("/remote?code=", pairing.Text, StringComparison.Ordinal);
                Assert.NotNull(form.LanRouterForTests);
                Assert.NotNull(form.LocalControlForTests);
                Assert.NotNull(form.LanServerForTests);
                Assert.True(form.LanServerForTests!.IsRunning);

                form.SetLoadWarningForTests("Your PC is falling behind — try Lower video quality.");
                var status = form.LocalControlForTests!.SnapshotStatus();
                Assert.Contains("falling behind", status.LoadWarningPlain, StringComparison.OrdinalIgnoreCase);

                var router = form.LanRouterForTests!;
                var codeStart = pairing.Text.IndexOf("Code ", StringComparison.Ordinal);
                Assert.True(codeStart >= 0);
                var code = pairing.Text.Substring(codeStart + 5, 6);

                var response = router.Handle(new LocalLanRequest(
                    "GET",
                    "/api/remote/status",
                    "code=" + code,
                    Body: null, Host: "127.0.0.1"));
                Assert.Equal(200, response.StatusCode);
                using var doc = JsonDocument.Parse(response.BodyText);
                Assert.Equal("Not streaming", doc.RootElement.GetProperty("streamStatus").GetString());
                Assert.Contains(
                    "falling behind",
                    doc.RootElement.GetProperty("loadWarning").GetString(),
                    StringComparison.OrdinalIgnoreCase);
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
        Assert.True(done.Wait(TimeSpan.FromSeconds(60)), "STA PulseCast Remote test timed out.");
        if (threadFault is not null)
        {
            throw threadFault;
        }
    }

    [Theory]
    [InlineData(1100, 760)]
    [InlineData(880, 640)]
    public void RemoteControls_StayReachable_WithoutOverlap(int width, int height)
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
                form.Size = new Size(width, height);
                form.Show();
                form.PerformLayout();
                Application.DoEvents();

                var remote = form.Controls.Find("pulseCastRemoteButton", true).FirstOrDefault() as Button;
                var pairing = form.Controls.Find("remotePairingLabel", true).FirstOrDefault() as Label;
                var phone = form.Controls.Find("useMyPhoneButton", true).FirstOrDefault() as Button;
                Assert.NotNull(remote);
                Assert.NotNull(pairing);
                Assert.NotNull(phone);

                var settings = remote!.Parent?.Parent as Panel;
                Assert.NotNull(settings);
                Assert.True(settings!.AutoScroll, "Settings must scroll so PulseCast Remote stays reachable.");

                remote.Focus();
                settings.ScrollControlIntoView(remote);
                Application.DoEvents();

                var remoteRect = settings.RectangleToClient(remote.RectangleToScreen(remote.ClientRectangle));
                Assert.True(remoteRect.Width > 0 && remoteRect.Height > 0);
                Assert.False(
                    remote.Bounds.IntersectsWith(pairing!.Bounds) && remote.Parent == pairing.Parent,
                    "PulseCast Remote button and pairing label must not occupy the same cell.");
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
        Assert.True(done.Wait(TimeSpan.FromSeconds(60)), "STA remote layout test timed out.");
        if (threadFault is not null)
        {
            throw threadFault;
        }
    }
}
