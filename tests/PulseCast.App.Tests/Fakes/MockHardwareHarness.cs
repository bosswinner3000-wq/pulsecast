using System.Diagnostics;
using PulseCast.App.Capture;
using PulseCast.App.Models;
using PulseCast.App.Services;

namespace PulseCast.App.Tests.Fakes;

/// <summary>
/// Shared Windows-CI helpers for the mock hardware suite: stub FFmpeg, fake
/// encoder probes, idle/dying child processes, and bounded teardown.
/// </summary>
internal static class MockHardwareHarness
{
    public const string SecretStreamKey = "mock-hw-secret-key";

    public static string CreateStubFfmpeg(out string directory)
    {
        directory = Path.Combine(Path.GetTempPath(), "pulsecast-mock-hw-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "ffmpeg.exe");
        File.WriteAllText(path, "stub");
        return path;
    }

    public static void DeleteQuietly(string? directory)
    {
        if (directory is null)
        {
            return;
        }

        try { Directory.Delete(directory, recursive: true); } catch { /* ignore */ }
    }

    public static StreamConfig SyntheticConfig(
        string encoder = EncoderLabels.Auto,
        string? resolved = null,
        string serverUrl = "rtmp://localhost/live")
        => new()
        {
            ServerUrl = serverUrl,
            StreamKey = SecretStreamKey,
            Encoder = encoder,
            ResolvedFfmpegEncoder = resolved,
            BitrateKbps = 2500,
            InputKind = CaptureInputKind.Synthetic
        };

    public static StreamConfig CaptureConfig(int width, int height) => new()
    {
        ServerUrl = "rtmp://localhost/live",
        StreamKey = SecretStreamKey,
        Encoder = EncoderLabels.Windows,
        ResolvedFfmpegEncoder = "h264_mf",
        BitrateKbps = 2500,
        InputKind = CaptureInputKind.WindowsCapture,
        CaptureWidth = width,
        CaptureHeight = height,
        CaptureFrameRate = 30
    };

    public static StreamService CreateIdleService(
        string stub,
        List<string[]>? capturedArgs = null,
        List<Stream>? pipeClients = null)
    {
        return new StreamService(info =>
        {
            capturedArgs?.Add(info.ArgumentList.ToArray());
            if (pipeClients is not null)
            {
                ConnectCapturePipes(info, pipeClients);
            }

            return CreateIdleProcess();
        })
        {
            FfmpegPath = stub,
            GracefulQuitDeadline = TimeSpan.FromMilliseconds(200),
            ForcedExitDeadline = TimeSpan.FromSeconds(2),
            DrainDeadline = TimeSpan.FromMilliseconds(200)
        };
    }

    public static void ConnectCapturePipes(ProcessStartInfo info, List<Stream> clients)
    {
        foreach (var arg in info.ArgumentList)
        {
            if (arg.Contains("pulsecast-v-", StringComparison.Ordinal) ||
                arg.Contains("pulsecast-a-", StringComparison.Ordinal))
            {
                clients.Add(PipeTestIo.Connect(arg));
            }
        }

        if (clients.Count < 2)
        {
            throw new InvalidOperationException(
                "Capture pipe paths were not present on the stub FFmpeg argument list.");
        }
    }

    public static Process CreateIdleProcess()
    {
        var startInfo = new ProcessStartInfo
        {
            UseShellExecute = false,
            CreateNoWindow = true
        };

        if (OperatingSystem.IsWindows())
        {
            startInfo.FileName = "cmd.exe";
            startInfo.Arguments = "/c ping 127.0.0.1 -n 30 > nul";
        }
        else
        {
            startInfo.FileName = "/bin/sleep";
            startInfo.ArgumentList.Add("30");
        }

        return new Process { StartInfo = startInfo, EnableRaisingEvents = true };
    }

    public static Process CreateRedirectedProcess(ProcessStartInfo template, string windowsCommand, string unixScript)
    {
        template.ArgumentList.Clear();
        if (OperatingSystem.IsWindows())
        {
            template.FileName = "powershell.exe";
            template.ArgumentList.Add("-NoProfile");
            template.ArgumentList.Add("-Command");
            template.ArgumentList.Add(windowsCommand);
        }
        else
        {
            template.FileName = "/bin/sh";
            template.ArgumentList.Add("-c");
            template.ArgumentList.Add(unixScript);
        }

        return new Process { StartInfo = template, EnableRaisingEvents = true };
    }

    /// <summary>Exits at once with <paramref name="code"/>. cmd.exe starts much faster than PowerShell on CI.</summary>
    public static Process CreateExitProcess(ProcessStartInfo template, int code)
    {
        template.ArgumentList.Clear();
        template.FileName = "cmd.exe";
        template.Arguments = "/c exit " + code;
        return new Process { StartInfo = template, EnableRaisingEvents = true };
    }

    /// <summary>Runs <paramref name="command"/> in cmd.exe and keeps the template's redirected streams.</summary>
    public static Process CreateCommandProcess(ProcessStartInfo template, string command)
    {
        template.ArgumentList.Clear();
        template.FileName = "cmd.exe";
        template.Arguments = "/c " + command;
        return new Process { StartInfo = template, EnableRaisingEvents = true };
    }

    /// <summary>Waits for <paramref name="signal"/> and, on timeout, fails with the state that shows which stage stalled.</summary>
    public static async Task WaitOrDescribeAsync(
        Task signal, TimeSpan limit, string expected, StreamService service, Task start, Func<int> launches)
    {
        try
        {
            await signal.WaitAsync(limit);
        }
        catch (TimeoutException) when (!signal.IsCompleted)
        {
            Xunit.Assert.Fail(
                $"No {expected} within {limit.TotalSeconds:0} s. launches={launches()} status={service.Status} " +
                $"start={start.Status} failure={service.LastFailure} stderr={service.LastStderrRedacted}");
        }
    }

    public static async Task DisposeQuietly(
        StreamService? service,
        CaptureSession? session = null,
        FakeVideoCaptureSource? video = null,
        List<Stream>? clients = null,
        string? dir = null)
    {
        if (service is not null)
        {
            try
            {
                var dispose = service.DisposeAsync().AsTask();
                await Task.WhenAny(dispose, Task.Delay(TimeSpan.FromSeconds(5)));
            }
            catch
            {
                // Best-effort teardown; assertions already ran.
            }
        }

        if (session is not null)
        {
            try { await session.DisposeAsync(); } catch { /* ignore */ }
        }

        if (video is not null)
        {
            try { await video.DisposeAsync(); } catch { /* ignore */ }
        }

        if (clients is not null)
        {
            foreach (var client in clients.ToArray())
            {
                PipeTestIo.Close(client);
            }
        }

        DeleteQuietly(dir);
    }

    public static FfmpegProgressSnapshot Snap(double? fps, string? speed, long dropFrames = 0)
    {
        var raw = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["progress"] = "continue",
            ["drop_frames"] = dropFrames.ToString()
        };
        if (fps is not null)
        {
            raw["fps"] = fps.Value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        }

        if (speed is not null)
        {
            raw["speed"] = speed;
        }

        return FfmpegProgressSnapshot.FromDictionary(raw);
    }
}

/// <summary>
/// Scripted FFmpeg probe runner. Answers -version / -encoders / runtime lavfi
/// encodes without launching a real GPU encoder.
/// </summary>
internal sealed class FakeFfmpegProbeRunner : IProcessOutputRunner
{
    private readonly HashSet<string> _listed;
    private readonly HashSet<string> _runtimeOk;
    private readonly bool _versionTimeout;
    public List<IReadOnlyList<string>> Calls { get; } = new();

    public FakeFfmpegProbeRunner(
        IEnumerable<string> listedEncoders,
        IEnumerable<string>? runtimeOkHardware = null,
        bool versionTimeout = false)
    {
        _listed = new HashSet<string>(listedEncoders, StringComparer.OrdinalIgnoreCase);
        _runtimeOk = new HashSet<string>(
            runtimeOkHardware ?? listedEncoders.Where(FfmpegProbe.IsHardwareEncoderId),
            StringComparer.OrdinalIgnoreCase);
        _versionTimeout = versionTimeout;
    }

    public Task<ProcessOutputResult> RunAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        Calls.Add(arguments.ToArray());
        if (_versionTimeout && arguments.Contains("-version"))
        {
            return Task.FromResult(new ProcessOutputResult(-1, string.Empty, string.Empty, TimedOut: true));
        }

        if (arguments.Contains("-version"))
        {
            return Task.FromResult(new ProcessOutputResult(
                0,
                "ffmpeg version 7.1-mock Copyright (c) 2000-2024\n",
                string.Empty,
                TimedOut: false));
        }

        if (arguments.Contains("-encoders"))
        {
            var lines = _listed.Select(id => $" V..... {id,-22} mock {id}");
            return Task.FromResult(new ProcessOutputResult(
                0,
                "Encoders:\n" + string.Join('\n', lines) + "\n",
                string.Empty,
                TimedOut: false));
        }

        var encoderIndex = arguments.ToList().FindIndex(a => a == "-c:v");
        if (encoderIndex >= 0 && encoderIndex + 1 < arguments.Count)
        {
            var id = arguments[encoderIndex + 1];
            var ok = !FfmpegProbe.IsHardwareEncoderId(id) || _runtimeOk.Contains(id);
            return Task.FromResult(new ProcessOutputResult(
                ok ? 0 : 1,
                string.Empty,
                ok ? string.Empty : id + " runtime probe failed",
                TimedOut: false));
        }

        return Task.FromResult(new ProcessOutputResult(1, string.Empty, "unexpected probe args", TimedOut: false));
    }
}
