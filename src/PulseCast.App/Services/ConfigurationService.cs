using System.Text.Json;
using System.Text.Json.Nodes;
using PulseCast.App.Models;

namespace PulseCast.App.Services;

public static class ConfigurationService
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private static readonly HashSet<string> ForbiddenSecretProperties = new(StringComparer.OrdinalIgnoreCase)
    {
        "StreamKey",
        "stream_key",
        "streamkey",
        "AlsoStreamKey",
        "also_stream_key",
        "Password",
        "Secret"
    };

    private static string ConfigPath => Path.Combine(AppContext.BaseDirectory, "pulsecast.json");

    public static string ConfigFilePath => ConfigPath;

    public static StreamPreferences Load()
    {
        if (!File.Exists(ConfigPath))
        {
            return new StreamPreferences();
        }

        try
        {
            var raw = File.ReadAllText(ConfigPath);
            if (string.IsNullOrWhiteSpace(raw))
            {
                return new StreamPreferences();
            }

            var node = JsonNode.Parse(raw);
            if (node is not JsonObject obj)
            {
                return new StreamPreferences();
            }

            // Drop legacy secret fields before deserializing allowlisted preferences.
            foreach (var name in ForbiddenSecretProperties.ToArray())
            {
                obj.Remove(name);
            }

            var prefs = obj.Deserialize<StreamPreferences>(SerializerOptions) ?? new StreamPreferences();
            prefs.Encoder = EncoderLabels.NormalizeSaved(prefs.Encoder);
            // Property initializers run before deserialize. Legacy pulsecast.json without
            // Destination should infer from ServerUrl instead of keeping Local test.
            if (!HasProperty(obj, "Destination") || string.IsNullOrWhiteSpace(prefs.Destination))
            {
                prefs.Destination = OutputDestination.InferFromServerUrl(prefs.ServerUrl);
            }

            return prefs;
        }
        catch (JsonException)
        {
            return new StreamPreferences();
        }
        catch (IOException)
        {
            return new StreamPreferences();
        }
        catch (UnauthorizedAccessException)
        {
            return new StreamPreferences();
        }
    }

    public static void Save(StreamPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);

        var payload = new StreamPreferences
        {
            // Strip query/fragment so provider tokens in the URL never hit disk.
            ServerUrl = SanitizePersistedServerUrl(preferences.ServerUrl),
            Encoder = preferences.Encoder?.Trim() ?? "x264",
            BitrateKbps = preferences.BitrateKbps,
            Destination = string.IsNullOrWhiteSpace(preferences.Destination)
                ? OutputDestination.LocalTest
                : preferences.Destination.Trim(),
            RecordLocally = preferences.RecordLocally,
            LocalRecordingPath = string.IsNullOrWhiteSpace(preferences.LocalRecordingPath)
                ? null
                : preferences.LocalRecordingPath.Trim(),
            AlsoSendTo = string.IsNullOrWhiteSpace(preferences.AlsoSendTo)
                ? DualOutput.Off
                : preferences.AlsoSendTo.Trim(),
            AlsoServerUrl = SanitizePersistedServerUrl(preferences.AlsoServerUrl ?? string.Empty),
            ReplayBufferEnabled = preferences.ReplayBufferEnabled,
            ReplayBufferSeconds = ReplayBuffer.ClampSeconds(
                preferences.ReplayBufferSeconds <= 0 ? ReplayBuffer.DefaultSeconds : preferences.ReplayBufferSeconds),
            VirtualCameraEnabled = preferences.VirtualCameraEnabled,
            StudioModeEnabled = preferences.StudioModeEnabled,
            StudioTransition = string.IsNullOrWhiteSpace(preferences.StudioTransition)
                ? "Cut"
                : StudioMode.DisplayName(StudioMode.ParseTransition(preferences.StudioTransition)),
            HotkeyGoLive = string.IsNullOrWhiteSpace(preferences.HotkeyGoLive) ? "F9" : preferences.HotkeyGoLive.Trim(),
            HotkeyStop = string.IsNullOrWhiteSpace(preferences.HotkeyStop) ? "F10" : preferences.HotkeyStop.Trim(),
            HotkeyMute = string.IsNullOrWhiteSpace(preferences.HotkeyMute) ? "F8" : preferences.HotkeyMute.Trim(),
            HotkeyLayoutSwitch = string.IsNullOrWhiteSpace(preferences.HotkeyLayoutSwitch)
                ? "F7"
                : preferences.HotkeyLayoutSwitch.Trim(),
            LastSavedUtc = DateTime.UtcNow
        };

        var json = JsonSerializer.Serialize(payload, SerializerOptions);
        using (var document = JsonDocument.Parse(json))
        {
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (ForbiddenSecretProperties.Contains(property.Name))
                {
                    throw new InvalidOperationException("Refusing to persist a secret-bearing preference payload.");
                }
            }
        }

        var directory = Path.GetDirectoryName(ConfigPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var tempPath = ConfigPath + ".tmp";
        File.WriteAllText(tempPath, json);
        File.Move(tempPath, ConfigPath, overwrite: true);
    }

    public static void Save(StreamConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        Save(config.ToPreferences());
    }

    private static bool HasProperty(JsonObject obj, string name)
    {
        foreach (var property in obj)
        {
            if (string.Equals(property.Key, name, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    internal static string SanitizePersistedServerUrl(string? serverUrl)
    {
        var trimmed = serverUrl?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            return string.Empty;
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            // Keep a non-URI string without query/fragment characters as a last resort.
            var query = trimmed.IndexOfAny(['?', '#']);
            return query >= 0 ? trimmed[..query] : trimmed;
        }

        var builder = new UriBuilder(uri)
        {
            Query = string.Empty,
            Fragment = string.Empty,
            UserName = string.Empty,
            Password = string.Empty
        };
        return builder.Uri.GetLeftPart(UriPartial.Path).TrimEnd('/');
    }
}
