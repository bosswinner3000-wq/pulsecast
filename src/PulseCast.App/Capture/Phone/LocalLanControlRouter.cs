using System.Text.Json;
using PulseCast.App.Capture;
using PulseCast.App.Services;

namespace PulseCast.App.Capture.Phone;

public sealed record LocalLanRequest(string Method, string Path, string? Query, string? Body);

public sealed record LocalLanResponse(int StatusCode, string ContentType, string BodyText);

/// <summary>
/// Testable local-network router for phone camera + PulseCast Remote pages and the remote API.
/// TLS host soak remains Dev-owned; this is the command/status surface the listener wraps.
/// </summary>
public sealed class LocalLanControlRouter
{
    private readonly string _pairingCode;
    private readonly ILocalControlSurface _surface;
    private readonly string _phonePageHtml;
    private readonly string _remotePageHtml;

    public LocalLanControlRouter(
        string pairingCode,
        ILocalControlSurface surface,
        string phonePageHtml,
        string remotePageHtml)
    {
        if (string.IsNullOrWhiteSpace(pairingCode))
        {
            throw new ArgumentException("Pairing code is required.", nameof(pairingCode));
        }

        _pairingCode = pairingCode.Trim();
        _surface = surface ?? throw new ArgumentNullException(nameof(surface));
        _phonePageHtml = phonePageHtml ?? throw new ArgumentNullException(nameof(phonePageHtml));
        _remotePageHtml = remotePageHtml ?? throw new ArgumentNullException(nameof(remotePageHtml));
    }

    public LocalLanResponse Handle(LocalLanRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var path = NormalizePath(request.Path);
        var code = ReadQueryValue(request.Query, "code");
        if (!CodesMatch(code))
        {
            return new LocalLanResponse(403, "text/plain; charset=utf-8", "Pairing code required or incorrect.");
        }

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
                return Json(SerializeStatus(_surface.SnapshotStatus()));
            }
        }

        if (string.Equals(request.Method, "POST", StringComparison.OrdinalIgnoreCase)
            && path == "/api/remote/command")
        {
            return HandleCommand(request.Body);
        }

        return new LocalLanResponse(404, "text/plain; charset=utf-8", "Not found.");
    }

    private LocalLanResponse HandleCommand(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return new LocalLanResponse(400, "text/plain; charset=utf-8", "Command body required.");
        }

        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        if (!root.TryGetProperty("action", out var actionEl))
        {
            return new LocalLanResponse(400, "text/plain; charset=utf-8", "action required.");
        }

        var action = actionEl.GetString()?.Trim().ToLowerInvariant();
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
            case "apply-layout":
                if (!root.TryGetProperty("layout", out var layoutEl)
                    || !TryParseLayout(layoutEl.GetString(), out var layout))
                {
                    return new LocalLanResponse(400, "text/plain; charset=utf-8", "layout required.");
                }

                _surface.ApplyLayout(layout);
                break;
            default:
                return new LocalLanResponse(400, "text/plain; charset=utf-8", "Unknown action.");
        }

        return Json(SerializeStatus(_surface.SnapshotStatus()));
    }

    private static bool ReadMuted(JsonElement root) =>
        root.TryGetProperty("muted", out var mutedEl) && mutedEl.ValueKind == JsonValueKind.True;

    private static bool TryParseLayout(string? text, out NamedLayoutKind layout)
    {
        layout = NamedLayoutKind.Screen;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var normalized = text.Trim().Replace(" ", string.Empty, StringComparison.Ordinal);
        if (Enum.TryParse(normalized, ignoreCase: true, out layout))
        {
            return true;
        }

        if (string.Equals(text, "Screen and camera", StringComparison.OrdinalIgnoreCase))
        {
            layout = NamedLayoutKind.ScreenAndCamera;
            return true;
        }

        return false;
    }

    private static string SerializeStatus(RemoteSessionStatus status)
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
            ["desktopMuted"] = status.DesktopAudioMuted
        };
        return JsonSerializer.Serialize(payload);
    }

    private bool CodesMatch(string? code) =>
        !string.IsNullOrWhiteSpace(code)
        && string.Equals(code.Trim(), _pairingCode, StringComparison.OrdinalIgnoreCase);

    private static string NormalizePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return "/";
        }

        var trimmed = path.Trim();
        var q = trimmed.IndexOf('?', StringComparison.Ordinal);
        if (q >= 0)
        {
            trimmed = trimmed[..q];
        }

        if (!trimmed.StartsWith('/'))
        {
            trimmed = "/" + trimmed;
        }

        return trimmed.TrimEnd('/').ToLowerInvariant() switch
        {
            "" => "/",
            var p => p
        };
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

            if (string.Equals(Uri.UnescapeDataString(pieces[0]), key, StringComparison.OrdinalIgnoreCase))
            {
                return pieces.Length > 1 ? Uri.UnescapeDataString(pieces[1]) : string.Empty;
            }
        }

        return null;
    }

    private static LocalLanResponse Html(string body) =>
        new(200, "text/html; charset=utf-8", body);

    private static LocalLanResponse Json(string body) =>
        new(200, "application/json; charset=utf-8", body);
}
