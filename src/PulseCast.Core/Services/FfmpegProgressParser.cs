namespace PulseCast.App.Services;

/// <summary>
/// Parses FFmpeg <c>-progress</c> key=value blocks (typically written to stdout with
/// <c>-progress pipe:1 -nostats</c>). Tolerates malformed/truncated lines and N/A values.
/// </summary>
public sealed class FfmpegProgressParser
{
    private readonly Dictionary<string, string> _current = new(StringComparer.OrdinalIgnoreCase);

    public FfmpegProgressSnapshot? LastSnapshot { get; private set; }

    public event Action<FfmpegProgressSnapshot>? ProgressUpdated;

    /// <summary>
    /// Feed one line (without trailing newline). Returns a completed snapshot when a
    /// <c>progress=</c> terminator is seen; otherwise null.
    /// </summary>
    public FfmpegProgressSnapshot? IngestLine(string? line)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return null;
        }

        var trimmed = line.Trim();
        var eq = trimmed.IndexOf('=');
        if (eq <= 0 || eq == trimmed.Length - 1)
        {
            // Malformed / truncated — ignore the line, keep prior keys.
            return null;
        }

        var key = trimmed[..eq].Trim();
        var value = trimmed[(eq + 1)..].Trim();
        if (key.Length == 0)
        {
            return null;
        }

        _current[key] = value;

        if (!key.Equals("progress", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var snapshot = FfmpegProgressSnapshot.FromDictionary(_current);
        _current.Clear();
        LastSnapshot = snapshot;
        ProgressUpdated?.Invoke(snapshot);
        return snapshot;
    }

    /// <summary>
    /// Feed a chunk that may contain multiple lines or a partial trailing line.
    /// Returns any completed snapshots produced from the chunk.
    /// </summary>
    public IReadOnlyList<FfmpegProgressSnapshot> IngestChunk(ref string remainder, string chunk)
    {
        ArgumentNullException.ThrowIfNull(chunk);
        remainder ??= string.Empty;
        remainder += chunk;

        var results = new List<FfmpegProgressSnapshot>();
        int newline;
        while ((newline = IndexOfNewline(remainder)) >= 0)
        {
            var line = remainder[..newline];
            remainder = TrimLeadingNewlines(remainder[(newline + 1)..]);
            var snapshot = IngestLine(line);
            if (snapshot is not null)
            {
                results.Add(snapshot);
            }
        }

        return results;
    }

    private static int IndexOfNewline(string text)
    {
        var n = text.IndexOf('\n');
        var r = text.IndexOf('\r');
        if (n < 0) return r;
        if (r < 0) return n;
        return Math.Min(n, r);
    }

    private static string TrimLeadingNewlines(string text)
    {
        var i = 0;
        while (i < text.Length && (text[i] == '\n' || text[i] == '\r'))
        {
            i++;
        }

        return i == 0 ? text : text[i..];
    }
}

public sealed record FfmpegProgressSnapshot(
    string Progress,
    long? Frame,
    double? Fps,
    long? OutTimeUs,
    long? TotalSize,
    double? BitrateKbps,
    string? Speed,
    IReadOnlyDictionary<string, string> Raw)
{
    public TimeSpan? OutTime => OutTimeUs is null ? null : TimeSpan.FromTicks(OutTimeUs.Value * 10);

    public static FfmpegProgressSnapshot FromDictionary(IReadOnlyDictionary<string, string> values)
    {
        var copy = new Dictionary<string, string>(values, StringComparer.OrdinalIgnoreCase);
        copy.TryGetValue("progress", out var progress);
        return new FfmpegProgressSnapshot(
            Progress: progress ?? string.Empty,
            Frame: ParseInt64(copy, "frame"),
            Fps: ParseDouble(copy, "fps"),
            OutTimeUs: ResolveOutTimeUs(copy),
            TotalSize: ParseInt64(copy, "total_size"),
            BitrateKbps: ParseBitrateKbps(copy),
            Speed: copy.TryGetValue("speed", out var speed) ? speed : null,
            Raw: copy);
    }

    private static long? ResolveOutTimeUs(IReadOnlyDictionary<string, string> values)
    {
        var us = ParseInt64(values, "out_time_us");
        if (us is not null)
        {
            return us;
        }

        // Despite its name, FFmpeg writes out_time_ms in microseconds.
        return ParseInt64(values, "out_time_ms");
    }

    private static long? ParseInt64(IReadOnlyDictionary<string, string> values, string key)
    {
        if (!values.TryGetValue(key, out var raw) || IsNa(raw))
        {
            return null;
        }

        return long.TryParse(raw, out var parsed) ? parsed : null;
    }

    private static double? ParseDouble(IReadOnlyDictionary<string, string> values, string key)
    {
        if (!values.TryGetValue(key, out var raw) || IsNa(raw))
        {
            return null;
        }

        return double.TryParse(raw, System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : null;
    }

    private static double? ParseBitrateKbps(IReadOnlyDictionary<string, string> values)
    {
        if (!values.TryGetValue("bitrate", out var raw) || IsNa(raw))
        {
            return null;
        }

        // Typical: "1234.5kbits/s"
        raw = raw.Trim();
        const string suffix = "kbits/s";
        if (raw.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
        {
            raw = raw[..^suffix.Length].Trim();
        }

        return double.TryParse(raw, System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : null;
    }

    private static bool IsNa(string? value)
        => string.IsNullOrWhiteSpace(value)
           || value.Equals("N/A", StringComparison.OrdinalIgnoreCase);
}
