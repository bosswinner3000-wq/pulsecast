using System.Text.Json;
using PulseCast.App.Capture;
using PulseCast.App.Capture.Phone;
using PulseCast.App.Services;
using Xunit;

namespace PulseCast.App.Tests;

public class RemoteLeftoverFixTests
{
    private const string Code = "LEFT55";

    [Fact]
    public async Task Command_WaitsForOutcome_AndReportsFreshStatus()
    {
        var gate = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var status = StreamStatus.Stopped;
        var router = CreateRouter(_ => gate.Task, () => status, TimeSpan.FromSeconds(10));

        var pending = Task.Run(() => router.Handle(Command("go-live")));
        await Task.Delay(100);
        Assert.False(pending.IsCompleted);

        status = StreamStatus.Running;
        gate.SetResult(null);
        var response = await pending.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(200, response.StatusCode);
        using var doc = JsonDocument.Parse(response.BodyText);
        Assert.Equal("Streaming", doc.RootElement.GetProperty("streamStatus").GetString());
        Assert.False(doc.RootElement.TryGetProperty("commandError", out _));
    }

    [Fact]
    public void Command_ReportsFailure_WithoutExceptionText()
    {
        var failed = CreateRouter(_ => Task.FromResult<string?>("Nope."), () => StreamStatus.Stopped, TimeSpan.FromSeconds(5));
        using var doc = JsonDocument.Parse(failed.Handle(Command("save-replay")).BodyText);
        Assert.Equal("Nope.", doc.RootElement.GetProperty("commandError").GetString());

        var faulted = CreateRouter(
            _ => Task.FromException<string?>(new InvalidOperationException("private detail")),
            () => StreamStatus.Stopped,
            TimeSpan.FromSeconds(5));
        var body = faulted.Handle(Command("stop")).BodyText;
        Assert.Contains("commandError", body, StringComparison.Ordinal);
        Assert.DoesNotContain("private detail", body, StringComparison.Ordinal);
    }

    [Fact]
    public void SlowCommand_ReturnsAccepted_AndOtherCommandsStaySynchronous()
    {
        var gate = new TaskCompletionSource<string?>();
        var begun = new List<string>();
        var router = CreateRouter(action => { begun.Add(action); return gate.Task; }, () => StreamStatus.Starting, TimeSpan.FromMilliseconds(50));

        var response = router.Handle(Command("go-live"));
        Assert.Equal(202, response.StatusCode);
        using var doc = JsonDocument.Parse(response.BodyText);
        Assert.True(doc.RootElement.GetProperty("commandPending").GetBoolean());

        Assert.Equal(200, router.Handle(Command("set-privacy-off")).StatusCode);
        Assert.Equal(new[] { "go-live" }, begun);
    }

    [Fact]
    public void RemotePage_ShowsCommandOutcomes_AndKeepsPrivacyAvailable()
    {
        var html = RemoteControlPage.RenderHtml(new RemoteControlPageModel(Code, new[] { "Screen" }));
        Assert.Contains("status.commandError", html, StringComparison.Ordinal);
        Assert.Contains("status.commandPending", html, StringComparison.Ordinal);
        Assert.Contains("btn.id !== 'privacyOff'", html, StringComparison.Ordinal);
        Assert.Contains("return runPrivacy(body)", html, StringComparison.Ordinal);
        Assert.Contains("still working", html, StringComparison.Ordinal);
    }

    [Fact]
    public void PairedClient_IsNotCaughtByOverflowLockout_ButKeepsItsOwnLimit()
    {
        var limiter = new PairingAttemptLimiter();
        var router = CreateRouter(_ => null, () => StreamStatus.Stopped, TimeSpan.FromSeconds(1), limiter);
        const string phone = "192.168.1.20";
        Assert.Equal(200, router.Handle(Status(Code, phone)).StatusCode);

        for (var i = 0; i < PairingAttemptLimiter.MaxTrackedClients + 1; i++)
        {
            for (var j = 0; j < PairingSecrets.MaxFailedAttempts; j++)
            {
                limiter.RecordFailure($"10.4.{i / 256}.{i % 256}");
            }
        }

        Assert.Equal(429, router.Handle(Status(Code, "192.168.1.99")).StatusCode);
        Assert.Equal(200, router.Handle(Status(Code, phone)).StatusCode);

        for (var i = 0; i < PairingSecrets.MaxFailedAttempts; i++)
        {
            Assert.Equal(403, router.Handle(Status("WRONG1", phone)).StatusCode);
        }

        Assert.Equal(429, router.Handle(Status(Code, phone)).StatusCode);
    }

    private static LocalLanRequest Command(string action) =>
        new("POST", "/api/remote/command", "code=" + Code, $$"""{"action":"{{action}}"}""", Host: "127.0.0.1");

    private static LocalLanRequest Status(string code, string ip) =>
        new("GET", "/api/remote/status", "code=" + code, null, Host: "127.0.0.1", ClientIp: ip);

    private static LocalLanControlRouter CreateRouter(
        Func<string, Task<string?>?> begin,
        Func<StreamStatus> status,
        TimeSpan wait,
        PairingAttemptLimiter? limiter = null)
    {
        var surface = new LocalControlSurface(
            goLive: () => { },
            stop: () => { },
            new AudioMixer(),
            new LayoutSession(new PreviewLayerGraph()),
            status,
            loadWarningPlain: () => null)
        {
            BeginCommand = begin
        };
        var pairing = PhonePairingSession.Start("127.0.0.1", 8787, () => Code);
        return new LocalLanControlRouter(pairing, surface, "p", "r", limiter, dispatch: work => work())
        {
            CommandWait = wait
        };
    }
}
