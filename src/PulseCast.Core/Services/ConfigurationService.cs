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
        "Secret",
        "Passphrase",
        "Bearer",
        "Token",
        "Authorization"
    };

    private static string ConfigPath => Path.Combine(AppDataPaths.DataDirectory, AppDataPaths.ConfigFileName);

    public static string ConfigFilePath => ConfigPath;

    public static StreamPreferences Load()
        => TryLoad(out var preferences) ? preferences : new StreamPreferences();

    /// <summary>
    /// Reads <c>pulsecast.json</c>. Returns false when the file exists but cannot be
    /// read or parsed. Callers that persist a single field must not save in that case,
    /// or the write would replace the file with defaults.
    /// A missing or empty file returns true and default preferences.
    /// </summary>
    public static bool TryLoad(out StreamPreferences preferences) => TryLoad(ConfigPath, out preferences);

    internal static bool TryLoad(string path, out StreamPreferences preferences)
    {
        preferences = new StreamPreferences();
        if (!File.Exists(path))
        {
            return true;
        }

        try
        {
            var raw = File.ReadAllText(path);
            if (string.IsNullOrWhiteSpace(raw))
            {
                return true;
            }

            var node = JsonNode.Parse(raw);
            if (node is not JsonObject obj)
            {
                return false;
            }

            // A newer format reads as unreadable, so it and the saved keys are left alone.
            if (!CompatibilityPolicy.CanReadSettings(obj))
            {
                return false;
            }

            // Drop legacy secret fields before deserializing allowlisted preferences.
            foreach (var name in ForbiddenSecretProperties.ToArray())
            {
                obj.Remove(name);
            }

            var prefs = obj.Deserialize<StreamPreferences>(SerializerOptions) ?? new StreamPreferences();
            prefs.Encoder = EncoderLabels.NormalizeSaved(prefs.Encoder);
            // Property initializers run before deserialize. A legacy pulsecast.json that omits
            // Platform/Destination would otherwise keep the Local test initializer.
            if (!HasProperty(obj, "Platform") || string.IsNullOrWhiteSpace(prefs.Platform))
            {
                prefs.Platform = StreamingPlatform.InferFromServerUrl(prefs.ServerUrl);
            }

            if (!HasProperty(obj, "Destination") || string.IsNullOrWhiteSpace(prefs.Destination))
            {
                prefs.Destination = OutputDestination.FromPlatform(prefs.Platform, prefs.ServerUrl);
            }
            else if (string.IsNullOrWhiteSpace(prefs.Platform) || !HasProperty(obj, "Platform"))
            {
                prefs.Platform = OutputDestination.ToPlatform(prefs.Destination);
            }

            prefs.Destination = OutputDestination.NormalizeSaved(prefs.Destination);
            prefs.Platform = StreamingPlatform.NormalizeSaved(prefs.Platform);
            prefs.AlsoSendTo = OutputDestination.NormalizeSaved(prefs.AlsoSendTo);

            preferences = prefs;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static void Save(StreamPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        if (SafeMode.IsActive)
        {
            throw new IOException(SafeMode.ReadOnlyNotice);
        }

        var destination = string.IsNullOrWhiteSpace(preferences.Destination)
            ? OutputDestination.FromPlatform(preferences.Platform, preferences.ServerUrl)
            : preferences.Destination.Trim();
        var platform = string.IsNullOrWhiteSpace(preferences.Platform)
            ? OutputDestination.ToPlatform(destination)
            : preferences.Platform.Trim();

        var payload = new StreamPreferences
        {
            // Strip query/fragment so provider tokens, SRT passphrases, and WHIP secrets never hit disk.
            ServerUrl = SanitizePersistedServerUrl(preferences.ServerUrl),
            Encoder = EncoderLabels.NormalizeSaved(preferences.Encoder),
            BitrateKbps = preferences.BitrateKbps,
            Destination = destination,
            Platform = platform,
            AdvancedSettingsVisible = preferences.AdvancedSettingsVisible,
            FirstRunCompleted = preferences.FirstRunCompleted,
            SaveKeyForReuse = preferences.SaveKeyForReuse,
            SaveAlsoKeyForReuse = preferences.SaveAlsoKeyForReuse,
            RecordLocally = preferences.RecordLocally,
            LocalRecordingPath = string.IsNullOrWhiteSpace(preferences.LocalRecordingPath)
                ? null
                : preferences.LocalRecordingPath.Trim(),
            AlsoSendTo = string.IsNullOrWhiteSpace(preferences.AlsoSendTo)
                ? DualOutput.Off
                : preferences.AlsoSendTo.Trim(),
            AlsoServerUrl = SanitizePersistedServerUrl(preferences.AlsoServerUrl ?? string.Empty),
            TlsVerify = preferences.TlsVerify,
            TlsCaFilePath = string.IsNullOrWhiteSpace(preferences.TlsCaFilePath)
                ? null
                : preferences.TlsCaFilePath.Trim(),
            SrtEncryptionRequired = SrtEncryption.Remember(preferences.ServerUrl, preferences.SrtEncryptionRequired),
            AlsoSrtEncryptionRequired = SrtEncryption.Remember(preferences.AlsoServerUrl, preferences.AlsoSrtEncryptionRequired),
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
            HotkeySaveReplay = string.IsNullOrWhiteSpace(preferences.HotkeySaveReplay)
                ? "F11"
                : preferences.HotkeySaveReplay.Trim(),
            HotkeyTake = string.IsNullOrWhiteSpace(preferences.HotkeyTake)
                ? "F6"
                : preferences.HotkeyTake.Trim(),
            Sound = SoundPreferences.Normalize(preferences.Sound),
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
        // Preserve UI/session flags that live only on preferences, not on StreamConfig.
        var existing = Load();
        var prefs = config.ToPreferences();
        prefs.FirstRunCompleted = existing.FirstRunCompleted;
        prefs.AdvancedSettingsVisible = existing.AdvancedSettingsVisible;
        prefs.SaveKeyForReuse = existing.SaveKeyForReuse;
        prefs.SaveAlsoKeyForReuse = existing.SaveAlsoKeyForReuse;
        Save(prefs);
    }

    public static void MarkFirstRunCompleted()
    {
        // Finishing or skipping the guide must never replace an unreadable file
        // with defaults: the next launch would infer reuse off and delete saved keys.
        if (!TryLoad(out var prefs))
        {
            return;
        }

        prefs.FirstRunCompleted = true;
        Save(prefs);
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
