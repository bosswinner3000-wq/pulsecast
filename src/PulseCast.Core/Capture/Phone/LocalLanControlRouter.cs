using System.Text.Json;
using PulseCast.App.Capture;
using PulseCast.App.Services;

namespace PulseCast.App.Capture.Phone;

public sealed record LocalLanRequest(
    string Method,
    string Path,
    string? Query,
    string? Body,
    string? Host = null,
    string? Origin = null,
    int BodyByteCount = 0,
    string? ClientIp = null);

public sealed record LocalLanResponse(int StatusCode, string ContentType, string BodyText);

/// <summary>
/// Testable local-network router for phone camera + PulseCast Remote pages and the remote API.
/// TLS host soak remains Dev-owned; this is the command/status surface the listener wraps.
/// </summary>
public sealed class LocalLanControlRouter
{
    public const int MaxBodyBytes = 8 * 1024;
    public const int MaxPathChars = 256;

    private readonly PhonePairingSession _pairing;
    private readonly ILocalControlSurface _surface;
    private readonly string _phonePageHtml;
    private readonly string _remotePageHtml;
    private readonly PairingAttemptLimiter _limiter;
    private readonly HashSet<string> _allowedHosts;
    private readonly Func<Func<LocalLanResponse>, LocalLanResponse>? _dispatch;

    /// <summary>How long a command request waits for its outcome before answering 202.</summary>
    public TimeSpan CommandWait { get; init; } = TimeSpan.FromSeconds(3);

    /// <summary>Codes this app issued recently. An old tab sending one is refused but not counted as a guess.</summary>
    internal IReadOnlyList<string> RetiredCodes { get; init; } = [];

    private const int MaxLateResults = 8;
    private readonly object _lateGate = new();
    private readonly List<LateResult> _lateResults = new();
    private long _lastCommandId;

    private sealed record LateResult(long id, string? error);

    public LocalLanControlRouter(
        string pairingCode,
        ILocalControlSurface surface,
        string phonePageHtml,
        string remotePageHtml)
        : this(
            PhonePairingSession.Start("127.0.0.1", 8787, () => pairingCode, lifetime: TimeSpan.FromDays(1)),
            surface,
            phonePageHtml,
            remotePageHtml)
    {
    }

    public LocalLanControlRouter(
        PhonePairingSession pairing,
        ILocalControlSurface surface,
        string phonePageHtml,
        string remotePageHtml,
        PairingAttemptLimiter? limiter = null,
        IEnumerable<string>? allowedHosts = null,
        Func<Func<LocalLanResponse>, LocalLanResponse>? dispatch = null)
    {
        _dispatch = dispatch;
        _pairing = pairing ?? throw new ArgumentNullException(nameof(pairing));
        if (string.IsNullOrWhiteSpace(pairing.PairingCode))
        {
            throw new ArgumentException("Pairing code is required.", nameof(pairing));
        }

        _surface = surface ?? throw new ArgumentNullException(nameof(surface));
        _phonePageHtml = phonePageHtml ?? throw new ArgumentNullException(nameof(phonePageHtml));
        _remotePageHtml = remotePageHtml ?? throw new ArgumentNullException(nameof(remotePageHtml));
        _limiter = limiter ?? new PairingAttemptLimiter();
        _allowedHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (allowedHosts is not null)
        {
            foreach (var host in allowedHosts)
            {
                if (!string.IsNullOrWhiteSpace(host))
                {
                    _allowedHosts.Add(host.Trim());
                }
            }
        }
    }

    public LocalLanResponse Handle(LocalLanRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        try
        {
            return HandleCore(request);
        }
        catch (RemoteControlUnavailableException ex)
        {
            return Text(503, ex.Message);
        }
    }

    private LocalLanResponse HandleCore(LocalLanRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Host)
            || !HostAllowed(request.Host)
            || !OriginAllowed(request.Origin, request.Host))
        {
            return Text(403, "Host or origin is not allowed.");
        }

        if (!TryNormalizePath(request.Path, out var path))
        {
            return Text(400, "Path is not allowed.");
        }

        if (string.Equals(request.Method, "GET", StringComparison.OrdinalIgnoreCase) && path == "/health")
        {
            return Json(200, """{"ok":true}""");
        }

        if (_limiter.IsLockedOut(request.ClientIp))
        {
            return Text(429, "Too many pairing attempts. Wait and try again.");
        }

        if (!_pairing.IsActive)
        {
            return Text(403, "Pairing expired or stopped. Start PulseCast Remote again.");
        }

        var code = ReadQueryValue(request.Query, "code");
        if (!_pairing.Matches(code))
        {
            // A missing code or one this app retired cannot be a guess at the current code.
            if (PairingSecrets.Normalize(code).Length > 0
                && !RetiredCodes.Any(old => PairingSecrets.CodesEqual(code, old)))
            {
                _limiter.RecordFailure(request.ClientIp);
            }

            // The form submits to this same path, so every guess passes the limiter above.
            if (path == "/remote" && string.Equals(request.Method, "GET", StringComparison.OrdinalIgnoreCase))
            {
                return Html(RemotePairingPage.Render(PairingSecrets.Normalize(code).Length > 0)) with { StatusCode = 403 };
            }

            return Text(403, "Pairing code required or incorrect.");
        }

        // Valid requests never clear failures; they expire with PairingSecrets.FailureWindow.
        if (request.BodyByteCount > MaxBodyBytes
            || (request.Body is not null && request.Body.Length > MaxBodyBytes))
        {
            return Text(413, "Request body is too large.");
        }

        _limiter.RecordSuccess(request.ClientIp);
        _pairing.NoteUse();

        // One dispatch runs the command and its status snapshot together.
        var pending = new PendingCommand();
        var response = Dispatch(() => HandleAuthenticated(request, path, pending));
        return pending.Outcome is { } outcome ? AwaitCommand(outcome, pending.Id, response) : response;
    }

    private LocalLanResponse Dispatch(Func<LocalLanResponse> work) =>
        _dispatch is null
            ? work()
            : _dispatch(() => _pairing.IsActive
                ? work()
                : Text(403, "Pairing expired or stopped. Start PulseCast Remote again."));

    /// <summary>Waits off the UI thread, then reports the outcome with a fresh snapshot.</summary>
    private LocalLanResponse AwaitCommand(Task<string?> outcome, long id, LocalLanResponse accepted)
    {
        try
        {
            if (!outcome.Wait(CommandWait))
            {
                _ = outcome.ContinueWith(t =>
                {
                    _ = t.Exception;
                    var late = new LateResult(id, OutcomeError(t));
                    lock (_lateGate)
                    {
                        _lateResults.Add(late);
                        if (_lateResults.Count > MaxLateResults) _lateResults.RemoveAt(0);
                    }
                }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                return accepted;
            }
        }
        catch (AggregateException)
        {
            // Reported below without exception text.
        }

        var error = OutcomeError(outcome);
        return Dispatch(() => Json(200, SerializeStatus(_surface.SnapshotStatus(), error)));
    }

    private static string? OutcomeError(Task<string?> outcome) => outcome.IsCompletedSuccessfully
        ? outcome.Result
        : "PulseCast could not finish that. Check the PC.";

    private sealed class PendingCommand
    {
        public Task<string?>? Outcome { get; set; }
        public long Id { get; set; }
    }

    private LocalLanResponse HandleAuthenticated(LocalLanRequest request, string path, PendingCommand pending)
    {
        if (string.Equals(request.Method, "GET", StringComparison.OrdinalIgnoreCase))
        {
            if (path == "/phone")
            {
                return Html(_phonePageHtml);
            }

            if (path == "/remote")
            {
                return Html(_remotePageHtml);
            }

            if (path == "/api/remote/status")
            {
                return Json(200, SerializeStatus(_surface.SnapshotStatus()));
            }
        }

        if (string.Equals(request.Method, "POST", StringComparison.OrdinalIgnoreCase)
            && path == "/api/remote/command")
        {
            return HandleCommand(request.Body, pending);
        }

        return Text(404, "Not found.");
    }

    private LocalLanResponse HandleCommand(string? body, PendingCommand pending)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return Text(400, "Command body required.");
        }

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(body);
        }
        catch (JsonException)
        {
            return Text(400, "Command body must be JSON.");
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("action", out var actionEl)
                || actionEl.ValueKind != JsonValueKind.String)
            {
                return Text(400, "action required.");
            }

            var action = actionEl.GetString()?.Trim().ToLowerInvariant();
            if (action is "go-live" or "stop" or "save-replay" or "take"
                && _surface.TryBeginCommand(action) is { } outcome)
            {
                pending.Outcome = outcome;
                pending.Id = Interlocked.Increment(ref _lastCommandId);
                return Json(202, SerializeStatus(_surface.SnapshotStatus(), commandPending: true, commandId: pending.Id));
            }

            switch (action)
            {
                case "go-live":
                    _surface.GoLive();
                    break;
                case "stop":
                    _surface.Stop();
                    break;
                case "switch-layout":
                    _surface.SwitchLayout();
                    break;
                case "set-mic-muted":
                    _surface.SetMicrophoneMuted(ReadMuted(root));
                    break;
                case "set-desktop-muted":
                    _surface.SetDesktopAudioMuted(ReadMuted(root));
                    break;
                case "set-phone-mic-muted":
                    _surface.SetPhoneMicrophoneMuted(ReadMuted(root));
                    break;
                case "apply-layout":
                    if (!root.TryGetProperty("layout", out var layoutEl)
                        || layoutEl.ValueKind != JsonValueKind.String
                        || !TryParseLayout(layoutEl.GetString(), out var layout))
                    {
                        return Text(400, "layout required.");
                    }

                    _surface.ApplyLayout(layout);
                    break;
                case "save-replay":
                    _surface.SaveReplay();
                    break;
                case "take":
                    _surface.Take();
                    break;
                case "set-privacy-off":
                    _surface.SetPrivacyOff(ReadFlag(root, "privacyOff", defaultValue: true));
                    break;
                default:
                    return Text(400, "Unknown action.");
            }

            return Json(200, SerializeStatus(_surface.SnapshotStatus()));
        }
    }

    private bool HostAllowed(string? host)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return false;
        }

        if (_allowedHosts.Count == 0)
        {
            return true;
        }

        var trimmed = host.Trim();
        var colon = trimmed.LastIndexOf(':');
        var name = colon > 0 && trimmed.IndexOf(']') < 0 ? trimmed[..colon] : trimmed;
        return _allowedHosts.Contains(trimmed) || _allowedHosts.Contains(name);
    }

    private static bool OriginAllowed(string? origin, string? host)
    {
        if (string.IsNullOrWhiteSpace(origin))
        {
            return true;
        }

        if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri))
        {
            return false;
        }

        if (uri.Scheme is not ("http" or "https"))
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(host))
        {
            return false;
        }

        var hostName = host.Trim();
        var colon = hostName.LastIndexOf(':');
        if (colon > 0 && hostName.IndexOf(']') < 0)
        {
            hostName = hostName[..colon];
        }

        return string.Equals(uri.Host, hostName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(uri.Authority, host.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    private static bool ReadMuted(JsonElement root) => ReadFlag(root, "muted", defaultValue: false);

    private static bool ReadFlag(JsonElement root, string name, bool defaultValue) =>
        root.TryGetProperty(name, out var el)
            ? el.ValueKind == JsonValueKind.True
            : defaultValue;

    private static bool TryParseLayout(string? text, out NamedLayoutKind layout)
    {
        layout = NamedLayoutKind.Screen;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        // Match declared names only, so numeric values and comma lists never parse.
        var normalized = text.Trim().Replace(" ", string.Empty, StringComparison.Ordinal);
        foreach (var name in Enum.GetNames<NamedLayoutKind>())
        {
            if (string.Equals(name, normalized, StringComparison.OrdinalIgnoreCase))
            {
                layout = Enum.Parse<NamedLayoutKind>(name);
                return true;
            }
        }

        return false;
    }

    private string SerializeStatus(
        RemoteSessionStatus status,
        string? commandError = null,
        bool commandPending = false,
        long commandId = 0)
    {
        var payload = new Dictionary<string, object?>
        {
            ["streaming"] = status.IsStreaming,
            ["streamStatus"] = status.StreamStatusPlain,
            ["loadWarning"] = status.LoadWarningPlain,
            ["micSync"] = status.MicrophoneSyncPlain,
            ["desktopSync"] = status.DesktopSyncPlain,
            ["layout"] = status.Layout.ToString(),
            ["micMuted"] = status.MicrophoneMuted,
            ["desktopMuted"] = status.DesktopAudioMuted,
            ["privacyOff"] = status.PrivacyOff,
            ["replayEnabled"] = status.ReplayEnabled,
            ["studioEnabled"] = status.StudioEnabled,
            ["virtualCameraEnabled"] = status.VirtualCameraEnabled,
            ["alsoSendTo"] = status.AlsoSendToPlain
        };
        if (status.UpNextPlain is not null)
        {
            payload["upNext"] = status.UpNextPlain;
        }

        if (commandError is not null)
        {
            payload["commandError"] = commandError;
        }

        if (commandPending)
        {
            payload["commandPending"] = true;
            payload["commandId"] = commandId;
        }

        if (status.PhoneMicrophoneMuted is { } phoneMuted)
        {
            payload["phoneMicMuted"] = phoneMuted;
        }

        if (status.RecordOnly)
        {
            payload["recordOnly"] = true;
        }

        if (status.ServiceName is not null)
        {
            payload["service"] = status.ServiceName;
        }

        if (status.Outputs is not null)
        {
            payload["outputs"] = status.Outputs.Select(o => new { name = o.Name, state = o.State }).ToArray();
        }

        lock (_lateGate)
        {
            if (_lateResults.Count > 0)
            {
                payload["lateResults"] = _lateResults.ToArray();
            }
        }

        return JsonSerializer.Serialize(payload);
    }

    private static bool TryNormalizePath(string? path, out string normalized)
    {
        normalized = "/";
        if (string.IsNullOrWhiteSpace(path))
        {
            return true;
        }

        var trimmed = path.Trim();
        if (trimmed.Length > MaxPathChars
            || trimmed.Contains("..", StringComparison.Ordinal)
            || trimmed.Contains('\\', StringComparison.Ordinal)
            || trimmed.Contains('\0'))
        {
            return false;
        }

        var q = trimmed.IndexOf('?', StringComparison.Ordinal);
        if (q >= 0)
        {
            trimmed = trimmed[..q];
        }

        if (!trimmed.StartsWith('/'))
        {
            trimmed = "/" + trimmed;
        }

        normalized = trimmed.TrimEnd('/').ToLowerInvariant() switch
        {
            "" => "/",
            var p => p
        };
        return true;
    }

    private static string? ReadQueryValue(string? query, string key)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return null;
        }

        var q = query.StartsWith('?') ? query[1..] : query;
        foreach (var part in q.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var pieces = part.Split('=', 2);
            if (pieces.Length == 0)
            {
                continue;
            }

            try
            {
                if (string.Equals(Uri.UnescapeDataString(pieces[0]), key, StringComparison.OrdinalIgnoreCase))
                {
                    return pieces.Length > 1 ? Uri.UnescapeDataString(pieces[1]) : string.Empty;
                }
            }
            catch (UriFormatException)
            {
                return null;
            }
        }

        return null;
    }

    private static LocalLanResponse Html(string body) =>
        new(200, "text/html; charset=utf-8", body);

    private static LocalLanResponse Json(int status, string body) =>
        new(status, "application/json; charset=utf-8", body);

    private static LocalLanResponse Text(int status, string body) =>
        new(status, "text/plain; charset=utf-8", body);
}
