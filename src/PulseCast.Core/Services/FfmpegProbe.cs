using System.Diagnostics;
using System.Text;

namespace PulseCast.App.Services;

public sealed record FfmpegProbeResult(
    string ExecutablePath,
    string? VersionLine,
    IReadOnlyList<string> EncoderIds,
    string? Failure)
{
    /// <summary>FFmpeg lists h264_mf, but a test encode failed (for example Windows N without the Media Feature Pack).</summary>
    public bool FallbackRuntimeFailed { get; init; }
}

public interface IProcessOutputRunner
{
    Task<ProcessOutputResult> RunAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        TimeSpan timeout,
        CancellationToken cancellationToken = default);
}

public sealed record ProcessOutputResult(int ExitCode, string StandardOutput, string StandardError, bool TimedOut);

/// <summary>
/// Default runner that redirects stdout/stderr with a hard timeout.
/// Used only for short discovery probes, not for long-lived streaming.
/// </summary>
public sealed class ProcessOutputRunner : IProcessOutputRunner
{
    public const int MaxCapturedChars = 65_536;

    public async Task<ProcessOutputResult> RunAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentNullException.ThrowIfNull(arguments);

        var startInfo = new ProcessStartInfo
        {
            FileName = fileName,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
        var stdout = new StringBuilder();
        var stderr = new StringBuilder();
        process.OutputDataReceived += (_, e) => AppendBounded(stdout, e.Data);
        process.ErrorDataReceived += (_, e) => AppendBounded(stderr, e.Data);

        try
        {
            if (!process.Start())
            {
                return new ProcessOutputResult(-1, string.Empty, "Process failed to start.", TimedOut: false);
            }
        }
        catch (Exception ex)
        {
            return new ProcessOutputResult(-1, string.Empty, ex.Message, TimedOut: false);
        }

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout);
        try
        {
            await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch { /* ignore */ }
            try { await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false); } catch { /* ignore */ }

            if (cancellationToken.IsCancellationRequested)
            {
                throw;
            }

            return new ProcessOutputResult(-1, stdout.ToString(), stderr.ToString(), TimedOut: true);
        }

        return new ProcessOutputResult(process.ExitCode, stdout.ToString(), stderr.ToString(), TimedOut: false);
    }

    private static void AppendBounded(StringBuilder builder, string? line)
    {
        if (line is null || builder.Length >= MaxCapturedChars)
        {
            return;
        }

        var remaining = MaxCapturedChars - builder.Length;
        if (line.Length + Environment.NewLine.Length <= remaining)
        {
            builder.AppendLine(line);
            return;
        }

        if (remaining > 0)
        {
            builder.Append(line.AsSpan(0, remaining));
        }
    }
}

public sealed class FfmpegProbe
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(8);
    public static readonly TimeSpan RuntimeEncodeTimeout = TimeSpan.FromSeconds(12);

    private static readonly HashSet<string> HardwareEncoderIds = new(StringComparer.OrdinalIgnoreCase)
    {
        "h264_nvenc",
        "h264_qsv",
        "h264_amf"
    };

    private readonly IProcessOutputRunner _runner;
    private readonly TimeSpan _timeout;
    private readonly TimeSpan _runtimeTimeout;

    public FfmpegProbe(
        IProcessOutputRunner? runner = null,
        TimeSpan? timeout = null,
        TimeSpan? runtimeTimeout = null)
    {
        _runner = runner ?? new ProcessOutputRunner();
        _timeout = timeout ?? DefaultTimeout;
        _runtimeTimeout = runtimeTimeout ?? RuntimeEncodeTimeout;
    }

    public async Task<FfmpegProbeResult> ProbeAsync(
        string ffmpegPath,
        CancellationToken cancellationToken = default,
        bool verifyHardwareRuntime = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ffmpegPath);

        var version = await _runner.RunAsync(
            ffmpegPath,
            new[] { "-hide_banner", "-version" },
            _timeout,
            cancellationToken).ConfigureAwait(false);

        if (version.TimedOut)
        {
            return new FfmpegProbeResult(ffmpegPath, null, Array.Empty<string>(), "FFmpeg version probe timed out.");
        }

        if (version.ExitCode != 0 && string.IsNullOrWhiteSpace(version.StandardOutput))
        {
            var detail = string.IsNullOrWhiteSpace(version.StandardError)
                ? $"exit code {version.ExitCode}"
                : version.StandardError.Trim();
            return new FfmpegProbeResult(ffmpegPath, null, Array.Empty<string>(), $"FFmpeg version probe failed: {detail}");
        }

        var versionLine = version.StandardOutput
            .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault(static line => line.StartsWith("ffmpeg version", StringComparison.OrdinalIgnoreCase));

        var encoders = await _runner.RunAsync(
            ffmpegPath,
            new[] { "-hide_banner", "-encoders" },
            _timeout,
            cancellationToken).ConfigureAwait(false);

        if (encoders.TimedOut)
        {
            return new FfmpegProbeResult(ffmpegPath, versionLine, Array.Empty<string>(), "FFmpeg encoder probe timed out.");
        }

        var encoderIds = ParseEncoderIds(encoders.StandardOutput).ToList();
        var fallbackFailed = false;
        if (verifyHardwareRuntime)
        {
            encoderIds = await FilterHardwareByRuntimeAsync(ffmpegPath, encoderIds, cancellationToken)
                .ConfigureAwait(false);
            Predicate<string> isFallback = static id =>
                string.Equals(id, EncoderLabels.FallbackFfmpegId, StringComparison.OrdinalIgnoreCase);
            if (encoderIds.Exists(isFallback) &&
                !await TryRuntimeEncodeAsync(ffmpegPath, EncoderLabels.FallbackFfmpegId, cancellationToken)
                    .ConfigureAwait(false))
            {
                encoderIds.RemoveAll(isFallback);
                fallbackFailed = true;
            }
        }

        return new FfmpegProbeResult(ffmpegPath, versionLine, encoderIds, Failure: null)
        {
            FallbackRuntimeFailed = fallbackFailed
        };
    }

    /// <summary>
    /// Short lavfi→null encode. Proves the encoder can initialize on this machine
    /// (GPU/driver present), not merely that the FFmpeg build listed it in <c>-encoders</c>.
    /// </summary>
    public async Task<bool> TryRuntimeEncodeAsync(
        string ffmpegPath,
        string encoderId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ffmpegPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(encoderId);

        var args = new[]
        {
            "-hide_banner",
            "-loglevel", "error",
            "-f", "lavfi",
            // 640x360: some hardware encoders reject a 64x64 init probe.
            "-i", "color=c=black:s=640x360:d=1",
            "-frames:v", "1",
            "-c:v", encoderId.Trim(),
            "-f", "null",
            "-"
        };

        var result = await _runner.RunAsync(ffmpegPath, args, _runtimeTimeout, cancellationToken)
            .ConfigureAwait(false);
        return !result.TimedOut && result.ExitCode == 0;
    }

    public static bool IsHardwareEncoderId(string encoderId)
        => HardwareEncoderIds.Contains(encoderId);

    private async Task<List<string>> FilterHardwareByRuntimeAsync(
        string ffmpegPath,
        List<string> encoderIds,
        CancellationToken cancellationToken)
    {
        var kept = new List<string>(encoderIds.Count);
        foreach (var id in encoderIds)
        {
            if (!IsHardwareEncoderId(id))
            {
                kept.Add(id);
                continue;
            }

            if (await TryRuntimeEncodeAsync(ffmpegPath, id, cancellationToken).ConfigureAwait(false))
            {
                kept.Add(id);
            }
        }

        return kept;
    }

    public static IReadOnlyList<string> ParseEncoderIds(string encodersOutput)
    {
        if (string.IsNullOrWhiteSpace(encodersOutput))
        {
            return Array.Empty<string>();
        }

        var ids = new List<string>();
        foreach (var raw in encodersOutput.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var line = raw.Trim();
            // Typical line: " V..... h264_mf              H264 via MediaFoundation / MPEG-4 AVC / MPEG-4 part 10"
            if (line.Length < 8)
            {
                continue;
            }

            if (line[0] is not ('V' or 'A' or 'S'))
            {
                continue;
            }

            // Skip the whole six-character flag column: real output includes "V....D h264_mf".
            var rest = line[6] == ' ' && !line.AsSpan(0, 6).Contains(' ')
                ? line[7..].TrimStart()
                : line[1..].TrimStart('.', ' ');
            if (rest.Length == 0)
            {
                continue;
            }

            var space = rest.IndexOf(' ');
            var id = space < 0 ? rest : rest[..space];
            if (id.Length > 0
                && id.All(static c => char.IsLetterOrDigit(c) || c is '_' or '-'))
            {
                ids.Add(id);
            }
        }

        return ids;
    }

    public static bool SupportsVideoEncoder(FfmpegProbeResult probe, string encoderId)
        => probe.EncoderIds.Any(id => string.Equals(id, encoderId, StringComparison.OrdinalIgnoreCase));
}
