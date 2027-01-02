using System.Collections.Concurrent;
using System.Drawing;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Windows.Forms;
using PulseCast.App.Capture;
using PulseCast.App.Services;
using PulseCast.App.UI;
using Xunit;

namespace PulseCast.App.Tests;

/// <summary>Real HTTP requests through LocalLanHttpServer against a live MainForm message loop.</summary>
[Collection("PulseCastConfigFile")]
public class MainFormRemoteHttpTests : IDisposable
{
    public MainFormRemoteHttpTests() => CleanupConfig();

    public void Dispose() => CleanupConfig();

    [Fact]
    public async Task RemoteHttpRequests_RunOnUiThread_WithoutCrossThreadErrors()
    {
        var previousChecks = Control.CheckForIllegalCrossThreadCalls;
        Control.CheckForIllegalCrossThreadCalls = true;
        var ready = new TaskCompletionSource<MainForm>(TaskCreationOptions.RunContinuationsAsynchronously);
        var uiFaults = new ConcurrentQueue<Exception>();
        var uiThreadId = 0;
        var statusChanges = new ConcurrentQueue<(string Text, int ThreadId)>();

        var uiThread = new Thread(() =>
        {
            try
            {
                Application.EnableVisualStyles();
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException, threadScope: true);
                Application.ThreadException += (_, e) => uiFaults.Enqueue(e.Exception);
                uiThreadId = Environment.CurrentManagedThreadId;

                using var form = new MainForm();
                form.SuppressFirstRunGuide = true;
                form.StartPosition = FormStartPosition.Manual;
                form.Location = new Point(-4000, -4000);
                form.Shown += (_, _) => form.BeginInvoke(() => ready.TrySetResult(form));
                Application.Run(form);
            }
            catch (Exception ex)
            {
                uiFaults.Enqueue(ex);
                ready.TrySetException(ex);
            }
        });
        uiThread.SetApartmentState(ApartmentState.STA);
        uiThread.IsBackground = true;
        uiThread.Start();

        MainForm? live = null;
        try
        {
            live = await ready.Task.WaitAsync(TimeSpan.FromSeconds(20));
            var form = live;

            var (code, port) = OnUi(form, () =>
            {
                var session = Find<Label>(form, "sessionStatusLabel");
                session.TextChanged += (_, _) => statusChanges.Enqueue((session.Text, Environment.CurrentManagedThreadId));
                var activity = Find<Label>(form, "activityLabel");
                activity.TextChanged += (_, _) => statusChanges.Enqueue((activity.Text, Environment.CurrentManagedThreadId));
                var layout = Find<ComboBox>(form, "layoutComboBox");
                layout.SelectedIndexChanged += (_, _) => statusChanges.Enqueue(("layout", Environment.CurrentManagedThreadId));
                var mic = Find<CheckBox>(form, "micMixerMuteCheckBox");
                mic.CheckedChanged += (_, _) => statusChanges.Enqueue(("mic", Environment.CurrentManagedThreadId));

                Find<Button>(form, "pulseCastRemoteButton").PerformClick();
                var pairing = Find<Label>(form, "remotePairingLabel").Text;
                var start = pairing.IndexOf("Code ", StringComparison.Ordinal);
                Assert.True(start >= 0, pairing);
                return (pairing.Substring(start + 5, 6), form.LanServerForTests!.Port);
            });

            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            var baseUrl = $"http://127.0.0.1:{port}";

            async Task<JsonElement> Send(string path, string? body = null)
            {
                var url = $"{baseUrl}{path}?code={code}";
                using var response = body is null
                    ? await http.GetAsync(url)
                    : await http.PostAsync(url, new StringContent(body, Encoding.UTF8, "application/json"));
                var text = await response.Content.ReadAsStringAsync();
                Assert.True(response.StatusCode == HttpStatusCode.OK, $"{path} {body}: {(int)response.StatusCode} {text}");
                using var doc = JsonDocument.Parse(text);
                return doc.RootElement.Clone();
            }

            Task<JsonElement> Command(string body) => Send("/api/remote/command", body);

            var status = await Send("/api/remote/status");
            Assert.Equal("Not streaming", status.GetProperty("streamStatus").GetString());
            Assert.Equal(DualOutput.Off, status.GetProperty("alsoSendTo").GetString());

            var layoutStatus = await Command("""{"action":"apply-layout","layout":"Camera"}""");
            Assert.Equal("Camera", layoutStatus.GetProperty("layout").GetString());
            Assert.Equal(NamedLayoutKind.Camera, OnUi(form, () =>
                ((NamedLayoutCatalog.Entry)Find<ComboBox>(form, "layoutComboBox").SelectedItem!).Kind));

            var muteStatus = await Command("""{"action":"set-mic-muted","muted":true}""");
            Assert.True(muteStatus.GetProperty("micMuted").GetBoolean());
            Assert.True(OnUi(form, () => Find<CheckBox>(form, "micMixerMuteCheckBox").Checked));

            var desktopStatus = await Command("""{"action":"set-desktop-muted","muted":true}""");
            Assert.True(desktopStatus.GetProperty("desktopMuted").GetBoolean());
            Assert.True(OnUi(form, () => Find<CheckBox>(form, "desktopMixerMuteCheckBox").Checked));

            var replayStatus = await Command("""{"action":"save-replay"}""");
            Assert.Contains("Replay is off", replayStatus.GetProperty("commandError").GetString(), StringComparison.Ordinal);
            Assert.Contains(statusChanges, change => change.Text.Contains("Replay buffer is off", StringComparison.Ordinal));
            Assert.Contains(statusChanges, change => change.Text == "Saving replay…");
            await WaitUntil(() => statusChanges.Any(change => change.Text.Contains("Replay buffer is off", StringComparison.Ordinal)));

            await Command("""{"action":"take"}""");
            Assert.Contains(statusChanges, change => change.Text.Contains("Studio mode is off", StringComparison.Ordinal));

            var privacyStatus = await Command("""{"action":"set-privacy-off","privacyOff":true}""");
            Assert.True(privacyStatus.GetProperty("privacyOff").GetBoolean());
            Assert.True(OnUi(form, () => form.SessionService.Preview.IsPrivacyCoverVisible));

            OnUi(form, () =>
            {
                form.SessionService.FfmpegPath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "missing-ffmpeg.exe");
                Find<ComboBox>(form, "destinationComboBox").SelectedItem = OutputDestination.LocalTest;
                Find<TextBox>(form, "serverUrlTextBox").Text = "rtmp://localhost/live";
                Find<TextBox>(form, "streamKeyTextBox").Text = "remote-test-key";
                Find<ComboBox>(form, "inputKindComboBox").SelectedIndex = 0;
                Assert.True(Find<Button>(form, "startStreamButton").Enabled, Find<Label>(form, "sessionStatusLabel").Text);
                return true;
            });

            var goLiveStatus = await Command("""{"action":"go-live"}""");
            if (!goLiveStatus.TryGetProperty("commandPending", out _))
            {
                Assert.Contains("could not go live", goLiveStatus.GetProperty("commandError").GetString(), StringComparison.Ordinal);
                Assert.False(goLiveStatus.GetProperty("streaming").GetBoolean());
            }

            Assert.Contains(statusChanges, change => change.Text == "Starting…");
            await WaitUntil(() => OnUi(form, () => form.SessionService.Status == StreamStatus.Failed
                && Find<Button>(form, "stopStreamButton").Enabled));

            await Command("""{"action":"stop"}""");
            Assert.Contains(statusChanges, change => change.Text == "Stopping…");
            await WaitUntil(() => OnUi(form, () => form.SessionService.Status == StreamStatus.Stopped
                && !Find<Button>(form, "stopStreamButton").Enabled));

            Assert.All(statusChanges, change => Assert.Equal(uiThreadId, change.ThreadId));

            // Stopping the remote while a request waits for the UI thread must not deadlock.
            var dispatcher = OnUi(form, () => form.RemoteDispatcherForTests!);
            using var blocked = new ManualResetEventSlim(false);
            using var release = new ManualResetEventSlim(false);
            var stopTask = Task.Run(() => OnUi(form, () =>
            {
                blocked.Set();
                release.Wait(TimeSpan.FromSeconds(10));
                Find<Button>(form, "pulseCastRemoteButton").PerformClick();
                return true;
            }));
            Assert.True(blocked.Wait(TimeSpan.FromSeconds(10)));
            var pending = http.GetAsync($"{baseUrl}/api/remote/status?code={code}");
            await WaitUntil(() => dispatcher.WaitingCount > 0);
            release.Set();
            await stopTask.WaitAsync(TimeSpan.FromSeconds(10));
            using var stopped = await pending.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(HttpStatusCode.ServiceUnavailable, stopped.StatusCode);
            Assert.Equal("Remote is stopped.", await stopped.Content.ReadAsStringAsync());
        }
        finally
        {
            if (live is not null && !live.IsDisposed && live.IsHandleCreated)
            {
                live.BeginInvoke(live.Close);
            }

            Assert.True(uiThread.Join(TimeSpan.FromSeconds(15)), "MainForm message loop did not exit.");
            Control.CheckForIllegalCrossThreadCalls = previousChecks;
        }

        Assert.Empty(uiFaults);
    }

    [Fact]
    public async Task UiThreadDispatcher_RejectsCallsWithoutHandle_AndAfterDetach()
    {
        var created = new TaskCompletionSource<UiThreadDispatcher>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var done = new ManualResetEventSlim(false);
        var calls = 0;

        var thread = new Thread(() =>
        {
            using var owner = new Control();
            created.SetResult(new UiThreadDispatcher(owner));
            done.Wait(TimeSpan.FromSeconds(10));
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();

        try
        {
            var dispatcher = await created.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Throws<RemoteControlUnavailableException>(() => dispatcher.Invoke(() => Interlocked.Increment(ref calls)));
            dispatcher.Detach();
            Assert.Throws<RemoteControlUnavailableException>(() => dispatcher.Invoke(() => Interlocked.Increment(ref calls)));
            Assert.Equal(0, calls);
        }
        finally
        {
            done.Set();
            thread.Join(TimeSpan.FromSeconds(10));
        }
    }

    [Fact]
    public async Task UiThreadDispatcher_SkipsTimedOutWork_AndWaitsForStartedWork()
    {
        var created = new TaskCompletionSource<(Control Owner, UiThreadDispatcher Dispatcher)>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        using var pump = new ManualResetEventSlim(false);
        using var done = new ManualResetEventSlim(false);
        var calls = 0;

        var thread = new Thread(() =>
        {
            using var owner = new Control();
            _ = owner.Handle;
            created.SetResult((owner, new UiThreadDispatcher(owner, TimeSpan.FromMilliseconds(500))));
            pump.Wait(TimeSpan.FromSeconds(10));
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
            while (!done.IsSet && DateTime.UtcNow < deadline)
            {
                Application.DoEvents();
                Thread.Sleep(10);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();

        try
        {
            var (owner, dispatcher) = await created.Task.WaitAsync(TimeSpan.FromSeconds(10));

            Assert.Throws<RemoteControlUnavailableException>(() => dispatcher.Invoke(() => Interlocked.Increment(ref calls)));
            pump.Set();
            OnUi(owner, () => true);
            Assert.Equal(0, calls);

            var result = dispatcher.Invoke(() =>
            {
                Thread.Sleep(1000);
                return 42;
            });
            Assert.Equal(42, result);

            using var hold = new ManualResetEventSlim(false);
            try
            {
                var stuck = Assert.Throws<RemoteControlUnavailableException>(() => dispatcher.Invoke(() => hold.Wait(TimeSpan.FromSeconds(8))));
                Assert.Equal(UiThreadDispatcher.StillWorkingMessage, stuck.Message);
            }
            finally
            {
                hold.Set();
            }
        }
        finally
        {
            pump.Set();
            done.Set();
            thread.Join(TimeSpan.FromSeconds(10));
        }
    }

    private static T OnUi<T>(Control owner, Func<T> func) => owner.Invoke(func);

    private static T Find<T>(Control root, string name) where T : Control =>
        root.Controls.Find(name, true).OfType<T>().First();

    private static async Task WaitUntil(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "Timed out waiting for the MainForm state.");
            await Task.Delay(25);
        }
    }

    private static void CleanupConfig()
    {
        try
        {
            var configPath = ConfigurationService.ConfigFilePath;
            if (File.Exists(configPath))
            {
                File.Delete(configPath);
            }
        }
        catch (IOException)
        {
            // Best-effort cleanup.
        }
    }
}
