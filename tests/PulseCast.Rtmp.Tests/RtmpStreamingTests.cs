using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Windows.Threading;
using PulseCast.App.Capture;
using PulseCast.App.Services;
using PulseCast.App.Tests.Fakes;
using PulseCast.Studio;
using PulseCast.Studio.ViewModels;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace PulseCast.Rtmp.Tests;

/// <summary>Runs only when the verified FFmpeg bundle sits beside the test assembly.</summary>
public sealed class BundledFfmpegFactAttribute : FactAttribute
{
    public BundledFfmpegFactAttribute()
    {
        if (!Directory.Exists(Path.Combine(AppContext.BaseDirectory, FfmpegLocator.BundleDirectoryName))
            && Environment.GetEnvironmentVariable("PULSECAST_REQUIRE_RTMP_TESTS") != "1")
        {
            Skip = "Needs the bundled FFmpeg. See docs/FFMPEG.md.";
        }
    }
}

/// <summary>
/// Streams from the WPF window through the real capture pipes and the bundled FFmpeg
/// to loopback receivers. Only the screen and microphone are simulated.
/// </summary>
public class RtmpStreamingTests
{
    private const int Width = 640, Height = 360;
    private const string Key = "rtmp-ci-dummy-key", AlsoKey = "rtmp-ci-dummy-second";

    [BundledFfmpegFact]
    public void GoLive_DeliversVideoAndAudio() => Run(rig =>
    {
        var server = rig.Server();
        rig.GoLive(server);
        var c = rig.Receiving(server);
        Assert.True(c.PublishName == Key, "The receiver got a different stream key.");
        rig.Until(() => rig.Vm.Badge == "LIVE" && rig.Window.Preview.HasFrame, "live badge and preview");
        rig.AssertMedia(c, Width, Height);
        Assert.DoesNotContain(Key, File.ReadAllText(ConfigurationService.ConfigFilePath));

        rig.Click();
        rig.Until(() => rig.Vm.IsEditing && c.Closed, "stop");
        Assert.Equal(StreamStatus.Stopped, rig.Service.Status);
    });

    [BundledFfmpegFact]
    public void DroppedConnection_Reconnects() => Run(rig =>
    {
        var server = rig.Server();
        rig.GoLive(server);
        rig.Receiving(server).Drop();

        var again = rig.Receiving(server, index: 1);
        Assert.Contains(StreamStatus.Reconnecting, rig.Statuses);
        Assert.True(again.PublishName == Key, "The receiver got a different stream key.");
        rig.Until(() => rig.Vm.Badge == "LIVE", "live again");
        rig.AssertMedia(again, Width, Height);
    });

    [BundledFfmpegFact]
    public void UntrustedRtmpsCertificate_IsRejected() => Run(rig =>
    {
        using var certificate = SelfSigned();
        var server = rig.Server(certificate);
        Assert.True(rig.Vm.TlsVerify);

        rig.GoLive(server);

        rig.Until(() => rig.Service.Status == StreamStatus.Failed && rig.Vm.IsEditing, "rejection");
        Assert.Contains("-tls_verify 1", rig.Service.LaunchArgumentsRedacted);
        Assert.DoesNotContain("ca_file", rig.Service.LaunchArgumentsRedacted);
        Assert.NotEmpty(server.Connections);
        Assert.All(server.Connections, c =>
        {
            Assert.False(c.HandshakeReceived, "RTMP data was sent over an untrusted TLS connection.");
            Assert.Null(c.PublishName);
        });
        Assert.DoesNotContain(Key, rig.Vm.Status);

        // Require the certificate rejection itself, so any other TLS failure cannot pass.
        // The bundle's SChannel backend ignores -ca_file, which rules out a trusted local
        // certificate without changing the Windows root store.
        Assert.Matches(@"(?i)\[tls @[^\]]*\] Creating security context failed \(0x80090325\)", rig.Service.LastStderrRedacted); // SEC_E_UNTRUSTED_ROOT
    });

    [BundledFfmpegFact]
    public void TwoDestinations_StreamAtOnce() => Run(rig =>
    {
        var first = rig.Server();
        var second = rig.Server();
        rig.Vm.AlsoSendTo = OutputDestination.CustomRtmp;
        rig.Vm.AlsoServerUrl = second.Url;
        rig.Window.AlsoKeyBox.Password = AlsoKey;
        rig.GoLive(first);

        var a = rig.Receiving(first);
        var b = rig.Receiving(second);
        Assert.True(a.PublishName == Key, "The first receiver got a different stream key.");
        Assert.True(b.PublishName == AlsoKey, "The second receiver got a different stream key.");

        var (seenA, seenB) = (a.VideoCount, b.VideoCount);
        rig.Until(() => a.VideoCount > seenA + 5 && b.VideoCount > seenB + 5, "both streams advancing");
        Assert.False(a.Closed || b.Closed);
        rig.Until(() => rig.Service.Lanes.Primary.Status == StreamStatus.Running
            && rig.Service.Lanes.Also?.Status == StreamStatus.Running, "both outputs running");

        rig.AssertMedia(a, Width, Height);
        rig.AssertMedia(b, rig.Service.Vertical.Width, rig.Service.Vertical.Height);
    });

    [BundledFfmpegFact]
    public void Reconnect_ContinuesTheSavedCopyInANewFile() => Run(rig =>
    {
        var server = rig.Server();
        var copy = Path.Combine(rig.Dir, "copy.mp4");
        rig.Service.RepublishBackoff = TimeSpan.FromMilliseconds(200);
        rig.Vm.SaveCopy = true;
        rig.Vm.RecordingPath = copy;
        rig.GoLive(server);
        var c = rig.Receiving(server);
        rig.Until(() => File.Exists(copy) && new FileInfo(copy).Length > 0, "saved copy");
        c.Drop();

        rig.Receiving(server, index: 1);
        rig.Until(() => rig.Service.ContinuedRecordingPath is not null, "new copy path");
        var next = rig.Service.ContinuedRecordingPath!;
        Assert.Equal(rig.Dir, Path.GetDirectoryName(next));
        Assert.Matches(@"^copy-\d{8}-\d{6}\.mp4$", Path.GetFileName(next));
        rig.Until(() => rig.Vm.Status.Contains(next), "new copy path in status");
        Assert.Equal(copy, rig.Vm.RecordingPath);
        rig.Click();
        rig.Until(() => rig.Vm.IsEditing, "stop");
        Assert.True(new FileInfo(copy).Length > 0 && new FileInfo(next).Length > 0);
        Assert.Contains(next, rig.Vm.Status);
    });

    [BundledFfmpegFact]
    public void ReceiverDown_KeepsRetrying_AndRecoversWhenItReturns() => Run(rig =>
    {
        var server = rig.Server();
        rig.Service.RepublishBackoff = TimeSpan.FromMilliseconds(50);
        // The first retry finds nothing listening, as it would while the receiver is down.
        var closed = new LocalRtmpServer();
        closed.Dispose();
        rig.BeforeLaunch = args =>
        {
            if (rig.Launches.Count == 1) args[^1] = args[^1].Replace(server.Url, closed.Url);
        };
        rig.GoLive(server);
        rig.Receiving(server).Drop();

        var again = rig.Receiving(server, index: 1);
        Assert.Equal(3, rig.Launches.Count);
        Assert.True(again.PublishName == Key, "The receiver got a different stream key.");
        rig.Until(() => rig.Vm.Badge == "LIVE", "live again");
    });

    [BundledFfmpegFact]
    public void SecondDestination_Reconnects_WhileTheFirstContinues() => Run(rig =>
    {
        var first = rig.Server();
        var second = rig.Server();
        rig.Service.RepublishBackoff = TimeSpan.FromMilliseconds(200);
        rig.Vm.AlsoSendTo = OutputDestination.CustomRtmp;
        rig.Vm.AlsoServerUrl = second.Url;
        rig.Window.AlsoKeyBox.Password = AlsoKey;
        rig.GoLive(first);

        var a = rig.Receiving(first);
        rig.Receiving(second).Drop();
        rig.Until(() => second.Connections.Count > 1 || rig.Service.Lanes.Also?.Status == StreamStatus.Failed,
            "second destination reconnecting");
        var again = rig.Receiving(second, index: 1);
        Assert.True(again.PublishName == AlsoKey, "The second receiver got a different stream key.");

        var seen = a.VideoCount;
        rig.Until(() => a.VideoCount > seen + 5, "first stream advancing");
        Assert.False(a.Closed);
        Assert.Single(first.Connections);
    });

    [BundledFfmpegFact]
    public void GpuEncoderFailingAfterPipesOpen_FallsBackToWindows() => Run(rig =>
    {
        var server = rig.Server();
        rig.Service.EncoderProbe = new FfmpegProbe(new FakeFfmpegProbeRunner(["h264_nvenc", "h264_mf"]));
        rig.Vm.Encoder = EncoderLabels.Auto;
        // A graphics card index that does not exist, so this fails even on a machine with one.
        rig.BeforeLaunch = args =>
        {
            var at = args.IndexOf("h264_nvenc");
            if (at < 0) return;
            args.Insert(at + 1, "-gpu");
            args.Insert(at + 2, "99");
        };
        rig.GoLive(server);

        // FFmpeg connects to the receiver before it opens the encoder.
        var c = rig.Receiving(server, index: 1);
        Assert.Equal(["h264_nvenc", "h264_mf"], rig.Launches.ToArray());
        Assert.True(rig.Service.LastEncoderSelection!.FellBack);
        rig.Until(() => rig.Vm.Badge == "LIVE" && rig.Vm.EncoderNote.Contains("graphics encoder"), "fallback note");
        rig.AssertMedia(c, Width, Height);
    });

    private static X509Certificate2 SelfSigned()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=127.0.0.1", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var names = new SubjectAlternativeNameBuilder();
        names.AddIpAddress(IPAddress.Loopback);
        request.CertificateExtensions.Add(names.Build());
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));
        using var created = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        // SChannel needs a key that is not ephemeral.
        return X509CertificateLoader.LoadPkcs12(created.Export(X509ContentType.Pfx), null);
    }

    private readonly Xunit.Abstractions.ITestOutputHelper _output;
    public RtmpStreamingTests(Xunit.Abstractions.ITestOutputHelper output) => _output = output;

    private void Run(Action<Rig> test)
    {
        ExceptionDispatchInfo? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                var rig = new Rig();
                try { test(rig); }
                catch (Exception ex)
                {
                    _output.WriteLine(ex.Message);
                    try { rig.Dispose(); } catch (Exception cleanup) { _output.WriteLine(cleanup.Message); }
                    throw;
                }
                rig.Dispose();
            }
            catch (Exception ex) { error = ExceptionDispatchInfo.Capture(ex); }
            finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        if (!thread.Join(TimeSpan.FromSeconds(28))) throw new TimeoutException("RTMP test timed out.");
        error?.Throw();
    }

    private sealed class Rig : IDisposable
    {
        private readonly List<LocalRtmpServer> _servers = [];
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly string _ffmpeg;

        public Rig()
        {
            var bundle = Path.Combine(AppContext.BaseDirectory, FfmpegLocator.BundleDirectoryName);
            Assert.True(FfmpegLocator.TryResolveBundle(bundle, out _ffmpeg), "No valid FFmpeg bundle beside the tests.");
            Dir = Directory.CreateTempSubdirectory("pulsecast-rtmp-").FullName;
            AppDataPaths.UseDirectoryForTests(Dir);
            StreamKeyStore.ResetForTests();
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());

            // Same factory as the default constructor, plus a check that the bundle is what runs.
            Service = new StreamService(info =>
            {
                if (!string.Equals(info.FileName, _ffmpeg, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("The app launched an FFmpeg outside the bundle.");
                BeforeLaunch?.Invoke(info.ArgumentList);
                Launches.Enqueue(info.ArgumentList[info.ArgumentList.IndexOf("-c:v") + 1]);
                return new Process { StartInfo = info, EnableRaisingEvents = true };
            });
            Service.StatusChanged += Statuses.Enqueue;

            var dispatcher = Dispatcher.CurrentDispatcher;
            var source = new CaptureSourceChoice(Width, Height, (_, mixer) => new CaptureSession(
                new FakeVideoCaptureSource(Width, Height, b: 30, g: 60, r: 220, TimeSpan.FromMilliseconds(30)),
                new ToneSource(), null, mixer: mixer));
            Vm = new ShellViewModel(Service, new SessionHost
            {
                Post = a => dispatcher.BeginInvoke(a),
                PickSource = () => Task.FromResult(new PickedSource(new(CaptureSelectionOutcome.Selected, "Fake display", "test", null), source)),
                CaptureSupported = () => true
            });
            Window = new MainWindow(Vm);
            Vm.Encoder = EncoderLabels.Windows;
            Vm.BitrateText = "1000";
            Vm.PickScreen.Execute(null);
        }

        public string Dir { get; }
        public StreamService Service { get; }
        public ShellViewModel Vm { get; }
        public MainWindow Window { get; }
        public ConcurrentQueue<StreamStatus> Statuses { get; } = new();
        public ConcurrentQueue<string> Launches { get; } = new();
        public Action<System.Collections.ObjectModel.Collection<string>>? BeforeLaunch { get; set; }

        public LocalRtmpServer Server(X509Certificate2? certificate = null)
        {
            var server = new LocalRtmpServer(certificate);
            _servers.Add(server);
            return server;
        }

        public void GoLive(LocalRtmpServer server)
        {
            Vm.Destination = OutputDestination.CustomRtmp;
            Vm.ServerUrl = server.Url;
            Window.KeyBox.Password = Key;
            Click();
        }

        public void Click()
        {
            Until(() => Window.GoLiveButton.Command?.CanExecute(null) == true, "Go live button");
            Window.GoLiveButton.Command.Execute(null);
        }

        public RtmpConnection Receiving(LocalRtmpServer server, int index = 0)
        {
            Until(() => server.Connections.Count > index && server.Connections[index] is { VideoCount: >= 15, AudioCount: >= 20 },
                $"media on connection {index + 1}", failFast: true);
            return server.Connections[index];
        }

        public void AssertMedia(RtmpConnection c, int width, int height)
        {
            var video = c.Video;
            var audio = c.Audio;
            Assert.True(video[^1].Timestamp > video[0].Timestamp, "Video timestamps did not advance.");
            Assert.True(audio[^1].Timestamp > audio[0].Timestamp, "Audio timestamps did not advance.");

            // The source is mostly red, so V is high and U is low.
            var (y, u, v) = MediaCheck.DecodeFirstFrame(c, _ffmpeg, Dir, width, height);
            Assert.True(v > 170 && u < 115, $"Decoded color was Y={y} U={u} V={v}.");

            var peak = MediaCheck.DecodeAudioPeak(c, Dir);
            Assert.True(peak > 2000, $"Decoded audio was too quiet (peak {peak}).");
        }

        private string Why() => DiagnosticRedactor.Redact(
            $"status={Service.Status} ui='{Vm.Status}' failure='{Service.LastFailure}' stderr='{Service.LastStderrRedacted}' " +
            $"also='{Service.LastAlsoStderrRedacted}' seen=[{string.Join(",", Statuses)}] receivers=[" +
            string.Join("; ", _servers.SelectMany(s => s.Connections).Select(c => $"v={c.VideoCount} a={c.AudioCount} tls={c.TlsEstablished} {c.Error}")) + "]",
            Key, AlsoKey);

        public void Until(Func<bool> done, string what, bool failFast = false)
        {
            // Leaves time for cleanup inside the 30 second hang limit.
            while (!done())
            {
                if (_clock.Elapsed > TimeSpan.FromSeconds(20) || (failFast && Service.Status == StreamStatus.Failed))
                    Assert.Fail($"Gave up waiting for {what}. {Why()}");
                Pump();
                Thread.Sleep(15);
            }
        }

        private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);

        public void Dispose()
        {
            Window.Close();
            var shutdown = Vm.ShutdownAsync();
            var limit = Stopwatch.StartNew();
            while (!shutdown.IsCompleted && limit.Elapsed < TimeSpan.FromSeconds(7)) { Pump(); Thread.Sleep(15); }
            foreach (var server in _servers) server.Dispose();
            StreamKeyStore.ResetForTests();
            AppDataPaths.UseDirectoryForTests(AppContext.BaseDirectory);
            try { Directory.Delete(Dir, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            Assert.True(shutdown.IsCompleted, "Shutdown did not finish.");
        }
    }

    /// <summary>Simulated microphone playing a steady tone in real time.</summary>
    private sealed class ToneSource : IAudioCaptureSource
    {
        private CancellationTokenSource? _cts;
        private Task? _loop;

        public AudioEndpointInfo Endpoint { get; } = new("tone-mic", "Tone microphone", AudioEndpointRole.Microphone, IsDefault: true);
        public int Generation { get; private set; }
        public bool IsLost => false;
        public event Action? DeviceLost { add { } remove { } }

        public Task StartAsync(BoundedSampleQueue<AudioChunkSample> sink, PrivacyGate privacy, CopyAccounting copies, CancellationToken cancellationToken)
        {
            Generation++;
            _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var token = _cts.Token;
            _loop = Task.Run(async () =>
            {
                var clock = Stopwatch.StartNew();
                long chunk = 0;
                while (!token.IsCancellationRequested)
                {
                    for (; chunk <= clock.ElapsedMilliseconds / 10; chunk++)
                    {
                        if (!privacy.TryAdmit()) continue;
                        var pcm = new byte[CaptureSession.MixQuantumBytes];
                        for (var i = 0; i < pcm.Length / 4; i++)
                        {
                            var sample = (short)(8000 * Math.Sin(2 * Math.PI * 500 * i / 48000));
                            BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(i * 4), sample);
                            BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(i * 4 + 2), sample);
                        }
                        sink.TryEnqueue(new AudioChunkSample(48000, 2, 16, chunk * 100_000, Generation, pcm, pcm.Length));
                    }
                    await Task.Delay(10, CancellationToken.None);
                }
            });
            return Task.CompletedTask;
        }

        public async Task StopAsync()
        {
            _cts?.Cancel();
            if (_loop is not null) await _loop;
        }

        public async ValueTask DisposeAsync() => await StopAsync();
    }
}
