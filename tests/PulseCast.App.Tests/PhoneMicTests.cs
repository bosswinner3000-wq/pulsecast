using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using PulseCast.App.Capture;
using PulseCast.App.Capture.Camera;
using PulseCast.App.Capture.Phone;
using PulseCast.App.Services;
using Xunit;

namespace PulseCast.App.Tests;

public sealed class PhoneMicTests : IAsyncLifetime
{
    private const string Authority = "192.168.1.5:8788";
    private const long Ms = 10_000;
    private static readonly byte[] Jpeg = ReplayJpeg.EncodeBgra(ReplayJpeg.SolidBgra(16, 16, 10, 200, 30), 16, 16);

    private readonly CameraDeviceHub _hub = new(new SimulatedCameraDeviceEnumerator(), new SimulatedCameraHotPlugWatcher());
    private readonly PhoneCameraFeed _feed = new();
    private readonly PhoneCameraRouter _router;
    private readonly CaptureSession _session;
    private readonly BoundedSampleQueue<VideoFrameSample> _frames = new(4);
    private long _now;
    private string _token = string.Empty;

    public PhoneMicTests()
    {
        var pairing = PhonePairingSession.Start("192.168.1.5", 8788, () => "ABC234", useHttps: true);
        _router = new PhoneCameraRouter(pairing, _feed, _hub, Authority);
        _session = new CaptureSession(null, new SilentSource(), null) { PhoneAudio = _feed, PhoneAudioClock = () => _now };
    }

    public async Task InitializeAsync()
    {
        _token = Field(Post(PhoneCameraRouter.PairPath, Encoding.UTF8.GetBytes("ABC234")), "session").GetString()!;
        _session.AudioPipeline.Start(1, 0);
        await _feed.Open(PhoneCameraFeed.Describe(16, 16).Modes[0])
            .StartAsync(_frames, _session.Privacy, _session.Copies, default);
    }

    public async Task DisposeAsync()
    {
        _router.Stop();
        await _session.DisposeAsync();
        _hub.Dispose();
    }

    private PhoneCameraResponse Post(string path, byte[] body, long? micros = null, int rate = 48_000, long epoch = 0, string? token = null) =>
        _router.Handle(new PhoneCameraRequest("POST", path, Authority, "https://" + Authority, token ?? _token, body, "192.168.1.9", epoch, micros, rate));

    private static JsonElement Field(PhoneCameraResponse response, string name)
    {
        Assert.Equal(200, response.Status);
        return JsonDocument.Parse(response.Body).RootElement.GetProperty(name);
    }

    private static byte[] Pcm(short value, int samples = 960)
    {
        var pcm = new byte[samples * 2];
        for (var i = 0; i < samples; i++)
        {
            BitConverter.TryWriteBytes(pcm.AsSpan(i * 2), value);
        }

        return pcm;
    }

    private PhoneCameraResponse Send(short value, long epoch = 0) =>
        Post(PhoneCameraRouter.AudioPath, Pcm(value), _now / 10, epoch: epoch);

    /// <summary>Advances the clock and returns the loudest mixed sample.</summary>
    private int Run(int ms)
    {
        var peak = 0;
        for (var i = 0; i < ms; i += 10)
        {
            _now += 10 * Ms;
            _session.AudioPipeline.Step(1, _now);
            while (_session.MixedAudioQueue.TryDequeue(out var chunk) && chunk is not null)
            {
                using (chunk)
                {
                    for (var b = 0; b < chunk.ByteLength; b += 4)
                    {
                        peak = Math.Max(peak, Math.Abs((int)BitConverter.ToInt16(chunk.Pcm[b..])));
                    }
                }
            }
        }

        return peak;
    }

    private int Speak(short value, long epoch = 0)
    {
        var peak = 0;
        for (var i = 0; i < 10; i++)
        {
            Send(value, epoch);
            peak = Math.Max(peak, Run(20));
        }

        return peak;
    }

    [Fact]
    public void Audio_NeedsSessionAndValidFormat()
    {
        Assert.Equal(0, _router.BodyLimit(PhoneCameraRouter.AudioPath, null));
        Assert.Equal(PhoneAvSync.MaxChunkBytes, _router.BodyLimit(PhoneCameraRouter.AudioPath, _token));
        Assert.Equal(401, Post(PhoneCameraRouter.AudioPath, Pcm(1000), 0, token: "nope").Status);
        Assert.Equal(400, Post(PhoneCameraRouter.AudioPath, Pcm(1000)).Status);
        Assert.Equal(400, Post(PhoneCameraRouter.AudioPath, Pcm(1000), 0, rate: 1).Status);
        Assert.Equal(400, Post(PhoneCameraRouter.AudioPath, [1, 2, 3], 0).Status);
        Assert.Equal(400, Post(PhoneCameraRouter.AudioPath, [], 0).Status);
        Assert.Equal(0, Run(100));
    }

    [Fact]
    public void Mixer_HasOwnVolumeAndMute()
    {
        var mixer = _session.Mixer;
        Assert.Same(mixer.Phone, mixer.Get(AudioMixerChannelId.Phone));
        mixer.Microphone.IsMuted = true;

        Assert.InRange(Speak(8000), 7990, 8010);
        Assert.True(mixer.Phone.PeakLevel > 0);

        mixer.Phone.Level = 0.5f;
        Run(100);
        Assert.InRange(Speak(8000), 3990, 4010);

        mixer.Phone.IsMuted = true;
        Run(100);
        Assert.Equal(0, Speak(8000));

        mixer.Phone.MonitoringEnabled = true;
        Assert.True(mixer.Monitor.IsRequested);
    }

    [Fact]
    public void DelayedAudio_DrainsAfterInputStops()
    {
        _session.Mixer.Phone.ManualSyncOffsetMs = 200;
        Assert.Equal(0, Speak(8000));
        Assert.True(Run(300) > 0);
        Assert.Equal(0, Run(100));
    }

    [Fact]
    public void OtherSampleRates_AreConverted()
    {
        var peak = 0;
        for (var i = 0; i < 10; i++)
        {
            Post(PhoneCameraRouter.AudioPath, Pcm(6000, 882), _now / 10, rate: 44_100);
            peak = Math.Max(peak, Run(20));
        }

        Assert.InRange(peak, 5990, 6010);
    }

    [Fact]
    public void Hide_SilencesBufferedAudio_AndRejectsOlderAudio()
    {
        Assert.True(Speak(8000) > 0);
        Send(8000);

        _feed.Hide();
        Assert.Equal(0, Run(200));
        Assert.True(Field(Send(8000), "hidden").GetBoolean());
        Assert.Equal(0, Run(100));

        _feed.Resume();
        // A phone that missed the Hide keeps sending under its old start.
        Assert.Equal(1, Field(Send(8000), "epoch").GetInt64());
        Assert.Equal(0, Speak(8000));
        Assert.True(Speak(8000, epoch: 1) > 0);
    }

    [Fact]
    public void SessionPrivacyOff_DropsPhoneAudio()
    {
        Assert.True(Speak(8000) > 0);
        Send(8000);
        _session.PrivacyOff();
        Send(8000);
        Assert.Equal(0, Run(100));
        _session.Privacy.EnableCapture();
        Assert.Equal(0, Run(200));
    }

    [Fact]
    public void Audio_StopsWithTheCamera()
    {
        Assert.True(Speak(8000) > 0);
        Post(PhoneCameraRouter.StopPath, []);
        Assert.Equal(0, Speak(8000));
    }

    [Fact]
    public void VideoWithoutAudio_IsNotHeld()
    {
        Post(PhoneCameraRouter.FramePath, Jpeg, 0);
        Assert.Equal(1, _frames.Count);
    }

    [Theory]
    [InlineData(10, 80, 500)]    // video slower than audio
    [InlineData(40, 15, -500)]   // audio slower than video
    [InlineData(20, 60, 0)]
    public void AudioStaysInSyncWithVideo(int audioLagMs, int videoLagMs, int driftPpm)
    {
        var skews = Simulate(seconds: 240, audioLagMs, videoLagMs, driftPpm, jitterMs: 10);
        Assert.True(skews.Count > 200, $"only {skews.Count} markers matched");
        Assert.All(skews, s => Assert.InRange(s, -50, 50));
        var drift = skews.TakeLast(20).Average() - skews.Take(20).Average();
        Assert.InRange(drift, -33, 33);
    }

    /// <summary>
    /// Sends a click and a frame captured at the same instant once a second, through the
    /// feed and the mixer, and returns how far each click lands after its frame.
    /// </summary>
    private List<double> Simulate(int seconds, int audioLagMs, int videoLagMs, int driftPpm, int jitterMs)
    {
        var random = new Random(7);
        var scale = 1 + driftPpm / 1_000_000.0;
        long Phone(double realMs) => (long)(5_000_000 + realMs * scale * Ms);

        var arrivals = new PriorityQueue<(byte[]? Pcm, long Captured), double>();
        double lastAudio = 0, lastVideo = 0;
        for (var t = 0; t < seconds * 1000; t += 20)
        {
            var pcm = Pcm(t % 1000 == 500 ? (short)20000 : (short)0);
            lastAudio = Math.Max(lastAudio, t + 20 + audioLagMs + random.Next(jitterMs + 1));
            arrivals.Enqueue((pcm, Phone(t)), lastAudio);
            if (t % 1000 == 500)
            {
                lastVideo = Math.Max(lastVideo, t + videoLagMs + random.Next(jitterMs + 1));
                arrivals.Enqueue((null, Phone(t)), lastVideo);
            }
        }

        var clicks = new List<double>();
        var shown = new List<double>();
        var loud = false;
        long quanta = 0;
        for (var t = 5; t < seconds * 1000; t += 5)
        {
            _now = t * Ms;
            while (arrivals.TryPeek(out var item, out var due) && due <= t)
            {
                arrivals.Dequeue();
                if (item.Pcm is null)
                {
                    _feed.Accept(Jpeg, 0, out _, out _, item.Captured);
                }
                else
                {
                    _feed.AcceptAudio(item.Pcm, 48_000, item.Captured, 0);
                }
            }

            _session.AudioPipeline.Step(1, _now);
            while (_frames.TryDequeue(out var frame) && frame is not null)
            {
                frame.Dispose();
                shown.Add(t);
            }

            while (_session.MixedAudioQueue.TryDequeue(out var chunk) && chunk is not null)
            {
                using (chunk)
                {
                    for (var i = 0; i < 480; i++)
                    {
                        var on = BitConverter.ToInt16(chunk.Pcm[(i * 4)..]) > 10000;
                        if (on && !loud)
                        {
                            clicks.Add(quanta * 10 + i / 48.0);
                        }

                        loud = on;
                    }
                }

                quanta++;
            }
        }

        // Skip the first seconds while the shared delay settles.
        return shown.Where(v => v > 5000)
            .Select(v => clicks.Select(c => c - v).DefaultIfEmpty(double.MaxValue).MinBy(Math.Abs))
            .ToList();
    }

    [Fact]
    public async Task EndToEnd_AudioOverHttps_AndPrivacyOff()
    {
        var dir = Directory.CreateTempSubdirectory("pulsecast-mic-").FullName;
        try
        {
            await using var service = new StreamService(_ => throw new InvalidOperationException("No FFmpeg."), _hub);
            using var host = service.PhoneCamera = new PhoneCameraHost(
                service.PhoneCamera.Feed, _hub, new LocalHttpsCertificate(dir), () => IPAddress.Loopback, port: 0);
            Assert.Null(host.Start());
            using var cert = new LocalHttpsCertificate(dir).LoadOrCreate(IPAddress.Loopback);
            using var handler = new HttpClientHandler
            {
                ServerCertificateCustomValidationCallback = (_, c, _, _) => c?.Thumbprint == cert.Thumbprint
            };
            using var http = new HttpClient(handler) { BaseAddress = new Uri(new Uri(host.Pairing!.PairingUrl).GetLeftPart(UriPartial.Authority)) };
            Assert.Contains("registerProcessor", await http.GetStringAsync(PhoneWebAppPage.AudioWorkletPath));
            Assert.Equal(HttpStatusCode.Unauthorized, (await http.PostAsync(PhoneCameraRouter.AudioPath, new ByteArrayContent(Pcm(1)))).StatusCode);

            var paired = await (await http.PostAsync(PhoneCameraRouter.PairPath, new StringContent(host.Pairing.PairingCode)))
                .Content.ReadFromJsonAsync<JsonElement>();
            http.DefaultRequestHeaders.Add("X-PulseCast-Session", paired.GetProperty("session").GetString());
            http.DefaultRequestHeaders.Add("X-PulseCast-Epoch", "0");
            http.DefaultRequestHeaders.Add("X-PulseCast-Rate", "48000");
            http.DefaultRequestHeaders.Add("X-PulseCast-Time", "1000");

            var gate = new PrivacyGate();
            long now = 0;
            host.Feed.AttachAudio(() => now, gate);
            await using var source = host.Feed.Open(PhoneCameraFeed.Describe(16, 16).Modes[0]);
            await source.StartAsync(new BoundedSampleQueue<VideoFrameSample>(2), gate, new CopyAccounting(), default);

            (await http.PostAsync(PhoneCameraRouter.AudioPath, new ByteArrayContent(Pcm(5000)))).EnsureSuccessStatusCode();
            var heard = new byte[CaptureSession.MixQuantumBytes];
            Assert.Contains(Enumerable.Range(0, 10), i => host.Feed.ReadAudio(i * 10 * Ms, heard));

            service.PrivacyOff();
            Assert.DoesNotContain(Enumerable.Range(0, 10), i => host.Feed.ReadAudio(i * 10 * Ms, heard));
            var hidden = await (await http.PostAsync(PhoneCameraRouter.AudioPath, new ByteArrayContent(Pcm(5000))))
                .Content.ReadFromJsonAsync<JsonElement>();
            Assert.True(hidden.GetProperty("hidden").GetBoolean());
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Theory]
    [InlineData("allow")]
    [InlineData("deny")]
    [InlineData("lost")]
    [InlineData("lost-after-hide")]
    [InlineData("drift")]
    public async Task Page_HandlesMicPermission(string answer)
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
            await File.WriteAllTextAsync(page, PhoneWebAppPage.RenderHtml(new PhoneWebAppPageModel(string.Empty, ["720p"])));
            var start = new ProcessStartInfo(node) { RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "phone-page-harness.js"));
            start.ArgumentList.Add(page);
            start.ArgumentList.Add(answer);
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

    private sealed class SilentSource : IAudioCaptureSource
    {
        public AudioEndpointInfo Endpoint { get; } = new("manual/mic", "Mic", AudioEndpointRole.Microphone, IsDefault: true);
        public int Generation => 1;
        public bool IsLost => false;
        public event Action? DeviceLost { add { } remove { } }
        public Task StartAsync(BoundedSampleQueue<AudioChunkSample> sink, PrivacyGate privacy, CopyAccounting copies, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StopAsync() => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
