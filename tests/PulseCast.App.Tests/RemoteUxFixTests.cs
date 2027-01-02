using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using PulseCast.App.Capture;
using PulseCast.App.Capture.Camera;
using PulseCast.App.Capture.Phone;
using PulseCast.App.Services;
using Xunit;

namespace PulseCast.App.Tests;

public class RemoteUxFixTests
{
    private const string Code = "ABC234";

    private static string Page() => RemoteControlPage.RenderHtml(new RemoteControlPageModel(Code, ["Camera"]));

    [Theory]
    [InlineData("confirm")]
    [InlineData("hide")]
    [InlineData("mute")]
    [InlineData("outputs")]
    [InlineData("feedback")]
    [InlineData("offline")]
    public Task RemotePage_Behaves(string scenario) => RunPage("remote-page-harness.js", Page(), scenario);

    [Fact]
    public Task PhonePage_ReportsPcMuteAndRejectedAudio() =>
        RunPage("phone-page-harness.js", PhoneWebAppPage.RenderHtml(new PhoneWebAppPageModel(string.Empty, ["720p"])), "pc-mute");

    [Fact]
    public void RemoteButtonBorders_ReachThreeToOne()
    {
        var html = Page();
        var border = Regex.Match(html, @"--border:(#[0-9a-f]{6})").Groups[1].Value;
        var danger = Regex.Match(html, @"button\.danger \{[^}]*border-color: (#[0-9a-f]{6})").Groups[1].Value;
        foreach (var color in new[] { border, danger })
        {
            Assert.True(Contrast(color, "#0b1116") >= 3, color);
            Assert.True(Contrast(color, "#121a21") >= 3, color);
        }
    }

    [Fact]
    public void CodeEntryForm_KeepsTheLockout()
    {
        var surface = new LocalControlSurface(() => { }, () => { }, new AudioMixer(), new LayoutSession(new PreviewLayerGraph()),
            () => StreamStatus.Stopped, () => null);
        var router = new LocalLanControlRouter(Code, surface, "p", "r");
        LocalLanResponse Open(string? query) => router.Handle(new LocalLanRequest("GET", "/remote", query, null, "127.0.0.1", ClientIp: "192.168.1.20"));

        var form = Open(null);
        Assert.Equal(403, form.StatusCode);
        Assert.StartsWith("text/html", form.ContentType);
        Assert.Contains("name=\"code\"", form.BodyText);
        Assert.DoesNotContain(Code, form.BodyText);
        Assert.Equal("r", Open("code=" + Code).BodyText);

        for (var i = 0; i < PairingSecrets.MaxFailedAttempts; i++)
        {
            var wrong = Open("code=%3Cb%3E");
            Assert.Equal(403, wrong.StatusCode);
            Assert.Contains("not right", wrong.BodyText);
            Assert.DoesNotContain("<b>", wrong.BodyText);
        }

        Assert.Equal(429, Open("code=" + Code).StatusCode);
        Assert.Equal(429, Open(null).StatusCode);
    }

    [Fact]
    public async Task PhoneStatus_CarriesThePcMuteState()
    {
        using var hub = new CameraDeviceHub(new SimulatedCameraDeviceEnumerator(), new SimulatedCameraHotPlugWatcher());
        await using var service = new StreamService(_ => throw new InvalidOperationException("No FFmpeg."), hub);
        var pairing = PhonePairingSession.Start("192.168.1.5", 8788, () => Code, useHttps: true);
        var router = new PhoneCameraRouter(pairing, service.PhoneCamera.Feed, hub, "192.168.1.5:8788");
        JsonElement Post(string path, string? token, string body = "") => JsonDocument.Parse(router.Handle(
            new PhoneCameraRequest("POST", path, "192.168.1.5:8788", null, token, Encoding.UTF8.GetBytes(body), "192.168.1.9")).Body).RootElement;

        var token = Post(PhoneCameraRouter.PairPath, null, Code).GetProperty("session").GetString();
        Assert.False(Post(PhoneCameraRouter.StatusPath, token).GetProperty("micMuted").GetBoolean());
        service.Mixer.Phone.IsMuted = true;
        Assert.True(Post(PhoneCameraRouter.StatusPath, token).GetProperty("micMuted").GetBoolean());
        router.Stop();
    }

    private static double Contrast(string a, string b)
    {
        static double L(string hex)
        {
            double C(int at)
            {
                var v = int.Parse(hex.AsSpan(at, 2), NumberStyles.HexNumber) / 255.0;
                return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
            }

            return 0.2126 * C(1) + 0.7152 * C(3) + 0.0722 * C(5);
        }

        return (Math.Max(L(a), L(b)) + 0.05) / (Math.Min(L(a), L(b)) + 0.05);
    }

    private static async Task RunPage(string harness, string html, string scenario)
    {
        var node = (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(d => Path.Combine(d.Trim('"'), "node.exe"))
            .FirstOrDefault(File.Exists);
        if (node is null)
        {
            // Windows CI runners ship Node.js; a developer PC may not.
            Assert.NotEqual("true", Environment.GetEnvironmentVariable("GITHUB_ACTIONS"));
            return;
        }

        var dir = Directory.CreateTempSubdirectory("pulsecast-page-").FullName;
        try
        {
            var page = Path.Combine(dir, "page.html");
            await File.WriteAllTextAsync(page, html);
            var start = new ProcessStartInfo(node) { RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, harness));
            start.ArgumentList.Add(page);
            start.ArgumentList.Add(scenario);
            using var process = Process.Start(start)!;
            var error = await process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            Assert.True(process.ExitCode == 0, error);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
