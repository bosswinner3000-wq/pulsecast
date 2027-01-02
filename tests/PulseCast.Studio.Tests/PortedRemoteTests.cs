using System.Collections.Concurrent;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.Json;
using PulseCast.App.Capture;
using PulseCast.App.Services;
using PulseCast.Studio.ViewModels;
using Xunit;
using static PulseCast.Studio.Tests.Ported;

namespace PulseCast.Studio.Tests;

/// <summary>Real HTTP requests to the loopback remote, and the dispatch limits behind them.</summary>
[Collection("WPF")]
public class PortedRemoteTests
{
    private static Task<HttpResponseMessage> Request(HttpClient http, string url, string? body = null) => body is null
        ? http.GetAsync(url)
        : http.PostAsync(url, new StringContent(body, Encoding.UTF8, "application/json"));

    private static Func<string?, JsonElement> Client(HttpClient http, int port, ShellViewModel vm)
    {
        var code = vm.Remote.Code;
        return body =>
        {
            var path = body is null ? "status" : "command";
            var call = Request(http, $"http://127.0.0.1:{port}/api/remote/{path}?code={code}", body);
            Rig.Wait(call);
            using var response = call.Result;
            var read = response.Content.ReadAsStringAsync();
            Rig.Wait(read);
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"{path} {body}: {(int)response.StatusCode} {read.Result}");
            using var doc = JsonDocument.Parse(read.Result);
            return doc.RootElement.Clone();
        };
    }

    [Fact]
    public void HttpCommands_RunOnTheUiThread() => Run(rig =>
    {
        var port = UseRemote(rig);
        var vm = rig.OpenReady(failLaunch: true);
        var w = new MainWindow(vm);
        Layout(w);
        var ui = Environment.CurrentManagedThreadId;
        var changes = new ConcurrentQueue<(string Text, int Thread)>();
        vm.PropertyChanged += (_, e) => changes.Enqueue((e.PropertyName == nameof(vm.Status) ? vm.Status : "", Environment.CurrentManagedThreadId));
        vm.SourcePanel.PropertyChanged += (_, _) => changes.Enqueue(("", Environment.CurrentManagedThreadId));
        vm.Sound.Channels[0].PropertyChanged += (_, _) => changes.Enqueue(("", Environment.CurrentManagedThreadId));
        vm.Sound.Channels[1].PropertyChanged += (_, _) => changes.Enqueue(("", Environment.CurrentManagedThreadId));

        vm.Remote.Toggle.Execute(null);
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        var send = Client(http, port, vm);

        var status = send(null);
        Assert.Equal("Not streaming", status.GetProperty("streamStatus").GetString());
        // Left empty so the remote page omits "also send to Off".
        Assert.Null(status.GetProperty("alsoSendTo").GetString());

        Assert.Equal("Camera", send("""{"action":"apply-layout","layout":"Camera"}""").GetProperty("layout").GetString());
        Layout(w);
        Assert.Equal(NamedLayoutKind.Camera, ((NamedLayoutCatalog.Entry)w.SourcesEditor.LayoutBox.SelectedItem).Kind);

        Assert.True(send("""{"action":"set-mic-muted","muted":true}""").GetProperty("micMuted").GetBoolean());
        Assert.True(vm.Sound.Channels[0].IsMuted);
        Assert.True(send("""{"action":"set-desktop-muted","muted":true}""").GetProperty("desktopMuted").GetBoolean());
        Assert.True(vm.Sound.Channels[1].IsMuted);

        Assert.Contains("Replay is off", send("""{"action":"save-replay"}""").GetProperty("commandError").GetString());
        Rig.Until(() => changes.Any(c => c.Text.StartsWith("Turn on replay")), () => vm.Status);

        send("""{"action":"take"}""");
        Assert.StartsWith("Turn on studio mode", vm.Status);

        Assert.True(send("""{"action":"set-privacy-off","privacyOff":true}""").GetProperty("privacyOff").GetBoolean());
        Assert.True(rig.Service.Preview.IsPrivacyCoverVisible);

        var live = send("""{"action":"go-live"}""");
        if (!live.TryGetProperty("commandPending", out _))
        {
            Assert.Contains("could not go live", live.GetProperty("commandError").GetString());
            Assert.False(live.GetProperty("streaming").GetBoolean());
        }
        Rig.Until(() => rig.Service.Status == StreamStatus.Failed && vm.IsEditing && vm.GoLive.CanExecute(null), () => vm.Status);
        Assert.DoesNotContain(Rig.Key, vm.Status);

        send("""{"action":"stop"}""");
        Rig.Until(() => rig.Service.Status == StreamStatus.Stopped && vm.GoLive.CanExecute(null), () => $"{rig.Service.Status} {vm.Status}");

        Assert.NotEmpty(changes);
        Assert.All(changes, c => Assert.Equal(ui, c.Thread));
        w.Close();
    });

    [Fact]
    public void StoppingWhileARequestWaits_Answers503() => Run(rig =>
    {
        var port = UseRemote(rig);
        var vm = rig.Open();
        vm.Remote.Toggle.Execute(null);
        var dispatcher = (BoundedUiDispatcher)vm.Remote.Host.Dispatcher!;
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };

        // This thread is the UI thread, so the request waits until it is stopped here.
        var pending = http.GetAsync($"http://127.0.0.1:{port}/api/remote/status?code={vm.Remote.Code}");
        Assert.True(SpinWait.SpinUntil(() => dispatcher.WaitingCount > 0, TimeSpan.FromSeconds(3)));
        vm.Remote.Toggle.Execute(null);
        Rig.Wait(pending);
        using var stopped = pending.Result;
        Assert.Equal(HttpStatusCode.ServiceUnavailable, stopped.StatusCode);
        Assert.Equal("Remote is stopped.", stopped.Content.ReadAsStringAsync().GetAwaiter().GetResult());
    });

    [Fact]
    public void Status_CarriesTheLoadWarning() => Run(rig =>
    {
        var port = UseRemote(rig);
        var vm = rig.Open();
        Assert.Null(vm.Remote.Host.Server);
        Assert.Null(vm.Remote.Host.Router);
        vm.Remote.Toggle.Execute(null);
        Assert.Contains("/remote?code=", vm.Remote.Address);
        Assert.True(vm.Remote.Host.Server!.IsRunning);

        var session = (StreamSessionController)typeof(ShellViewModel)
            .GetField("_session", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(vm)!;
        session.LoadWarning.PlainText = "Your PC is falling behind.";
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        Assert.Contains("falling behind", Client(http, port, vm)(null).GetProperty("loadWarning").GetString());
    });

    [Fact]
    public async Task Dispatcher_RejectsCallsAfterDetach_AndWhenPostingFails()
    {
        var calls = 0;
        var d = new BoundedUiDispatcher(a => a());
        d.Detach();
        await Assert.ThrowsAsync<RemoteControlUnavailableException>(() => Task.Run(() => d.Invoke(() => ++calls)));
        Assert.Throws<RemoteControlUnavailableException>(() => d.Invoke(() => ++calls));

        var gone = new BoundedUiDispatcher(_ => throw new InvalidOperationException("closed"));
        var error = await Assert.ThrowsAsync<RemoteControlUnavailableException>(() => Task.Run(() => gone.Invoke(() => ++calls)));
        Assert.Equal("Remote is stopped.", error.Message);
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task Dispatcher_WaitsForStartedWork_UpToTheGraceLimit()
    {
        var d = new BoundedUiDispatcher(a => ThreadPool.QueueUserWorkItem(_ => a()),
            TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(2));
        Assert.Equal(42, await Task.Run(() => d.Invoke(() => { Thread.Sleep(1000); return 42; })));

        using var hold = new ManualResetEventSlim(false);
        var brief = new BoundedUiDispatcher(a => ThreadPool.QueueUserWorkItem(_ => a()),
            TimeSpan.FromMilliseconds(500), TimeSpan.FromMilliseconds(200));
        try
        {
            var stuck = await Assert.ThrowsAsync<RemoteControlUnavailableException>(() =>
                Task.Run(() => brief.Invoke(() => hold.Wait(TimeSpan.FromSeconds(8)))));
            Assert.Equal(BoundedUiDispatcher.StillWorkingMessage, stuck.Message);
        }
        finally { hold.Set(); }
    }
}
