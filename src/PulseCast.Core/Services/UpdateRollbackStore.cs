using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using PulseCast.App.Models;

namespace PulseCast.App.Services;

/// <summary>The version to go back to and the update that replaced it.</summary>
internal sealed record RollbackRecord(string From, string To, string PackageFile, string Sha256, bool Requested = false, string? Between = null);

/// <summary>
/// Keeps the previous app package and a copy of the settings files until the new version has
/// run a clean session. Saved-key ciphertext is never copied, moved, or deleted here.
/// </summary>
internal sealed partial class UpdateRollbackStore(string root, string dataDirectory)
{
    private string RollbackDirectory => Path.Combine(root, "rollback");
    private string SettingsDirectory => Path.Combine(RollbackDirectory, "settings");
    private string RecordPath => Path.Combine(RollbackDirectory, "rollback.json");
    private string KeptPackageDirectory => Path.Combine(root, "installed");
    private string SkippedPath => Path.Combine(root, "skipped-version.txt");

    public string StagingDirectory => Path.Combine(root, "staging");
    public string DataDirectory => dataDirectory;

    public string? SkippedVersion => File.Exists(SkippedPath) ? File.ReadAllText(SkippedPath).Trim() : null;

        public bool RestorePending(string current) => Read() is { Requested: true } record && record.From == current;

    public void Skip(string version)
    {
        Directory.CreateDirectory(root);
        File.WriteAllText(SkippedPath, version);
    }

    public RollbackRecord? Read()
    {
        if (!File.Exists(RecordPath)) return null;
        try
        {
            var record = JsonSerializer.Deserialize<RollbackRecord>(File.ReadAllText(RecordPath));
            return record is not null && IsPlainName(record.PackageFile) && record.From is not null && record.To is not null
                ? record
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public string PackagePath(RollbackRecord record) => Path.Combine(RollbackDirectory, record.PackageFile);

    /// <summary>Copies the installed package aside before a download can replace it.</summary>
    public void KeepInstalledPackage(string packagePath)
    {
        var target = Path.Combine(KeptPackageDirectory, Path.GetFileName(packagePath));
        if (File.Exists(target) && new FileInfo(target).Length == new FileInfo(packagePath).Length) return;
        DeleteDirectory(KeptPackageDirectory);
        Directory.CreateDirectory(KeptPackageDirectory);
        File.Copy(packagePath, target + ".tmp", overwrite: true);
        File.Move(target + ".tmp", target);
    }

    public string? KeptPackage => Directory.Exists(KeptPackageDirectory)
        ? Directory.EnumerateFiles(KeptPackageDirectory, "*.nupkg").FirstOrDefault()
        : null;

    /// <summary>Records the way back just before <paramref name="from"/> is replaced by <paramref name="to"/>.</summary>
    public void Prepare(string from, string to, string? installedPackage)
    {
        if (Read() is { } earlier && earlier.To == from && !earlier.Requested)
        {
            // This version never ran a clean session, so keep the last one that did.
            Write(earlier with { To = to, Between = from });
            return;
        }

        Discard();
        if (installedPackage is null) return;
        Directory.CreateDirectory(SettingsDirectory);
        var record = new RollbackRecord(from, to, Path.GetFileName(installedPackage), Hash(installedPackage));
        File.Copy(installedPackage, PackagePath(record));
        if (Directory.Exists(dataDirectory))
        {
            foreach (var file in Directory.EnumerateFiles(dataDirectory, "*.json"))
            {
                File.Copy(file, Path.Combine(SettingsDirectory, Path.GetFileName(file)));
            }
        }

        Write(record);
    }

    public void MarkRequested(RollbackRecord record, bool requested) => Write(record with { Requested = requested });

    /// <summary>Call at startup before settings are read. Returns the record this version can roll back with.</summary>
    public RollbackRecord? Reconcile(string current)
    {
        DeleteDirectory(StagingDirectory);
        if (Read() is not { } record)
        {
            Discard();
            return null;
        }

        if (record.Between == current) Write(record = record with { To = current, Between = null }); // a chained update did not apply

        if (record.To == current)
        {
            if (record.Requested || record.Between is not null) Write(record = record with { Requested = false, Between = null }); // the downgrade did not happen, or the chained update did
            return record;
        }

        if (record.From == current)
        {
            if (!record.Requested) return null; // the update did not apply; the next attempt replaces this
            RestoreSettings();
            Skip(record.To);
        }

        Discard();
        DeleteDirectory(KeptPackageDirectory);
        return null;
    }

    public void Discard()
    {
        if (File.Exists(RecordPath)) File.Delete(RecordPath);
        DeleteDirectory(RollbackDirectory);
    }

    public void DiscardKeptPackage() => DeleteDirectory(KeptPackageDirectory);

    private void RestoreSettings()
    {
        Directory.CreateDirectory(dataDirectory);
        var config = Path.Combine(dataDirectory, AppDataPaths.ConfigFileName);
        var savedConfig = Path.Combine(SettingsDirectory, AppDataPaths.ConfigFileName);
        // Read choices the way the app does. A missing, empty, or malformed file states no choice.
        var current = LoadChoices(config);
        var hasPrimary = KeyMayExist(StreamKeySlot.Primary);
        var hasAlso = KeyMayExist(StreamKeySlot.Also);

        foreach (var file in Directory.EnumerateFiles(SettingsDirectory, "*.json"))
        {
            var name = Path.GetFileName(file);
            var bytes = File.ReadAllBytes(file);
            // A malformed snapshot is restored as is; the app keeps saved keys when it cannot read settings.
            if (name == AppDataPaths.ConfigFileName && LoadChoices(file) is { } before && ReadObject(file) is { } saved
                && (KeepKeyChoices(saved, before, current, hasPrimary, hasAlso) | KeepKeyDestinations(saved, before, current, hasPrimary, hasAlso)))
            {
                bytes = Serialize(saved);
            }
            else if (name == AppDataPaths.ConfigFileName && IsBlank(file))
            {
                var fresh = new JsonObject();
                if (KeepKeyChoices(fresh, new StreamPreferences(), current, hasPrimary, hasAlso) | KeepKeyDestinations(fresh, new StreamPreferences(), current, hasPrimary, hasAlso)) bytes = Serialize(fresh);
            }

            WriteAtomic(Path.Combine(dataDirectory, name), bytes);
        }

        // No saved layout before the update means the default layout.
        if (!File.Exists(Path.Combine(SettingsDirectory, AppDataPaths.LayoutsFileName)))
        {
            File.Delete(Path.Combine(dataDirectory, AppDataPaths.LayoutsFileName));
        }

        if (!File.Exists(savedConfig))
        {
            var fresh = new JsonObject();
            if (KeepKeyChoices(fresh, new StreamPreferences(), current, hasPrimary, hasAlso) | KeepKeyDestinations(fresh, new StreamPreferences(), current, hasPrimary, hasAlso)) WriteAtomic(config, Serialize(fresh));
            else File.Delete(config);
        }
    }

    private static bool IsBlank(string path) => string.IsNullOrWhiteSpace(File.ReadAllText(path));

    private static StreamPreferences? LoadChoices(string path)
    {
        try
        {
            return File.Exists(path) && !IsBlank(path) && ConfigurationService.TryLoad(path, out var prefs) ? prefs : null;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    private bool KeyMayExist(StreamKeySlot slot)
    {
        try
        {
            return (File.GetAttributes(Path.Combine(dataDirectory, StreamKeyStore.FileName(slot))) & FileAttributes.Directory) == 0;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    // The current choice wins: restoring an older "off" would
    // make the next launch delete it, and restoring an older "on" would undo opting out.
    // With no readable current choice, an existing key is always kept.
    private static bool KeepKeyChoices(JsonObject saved, StreamPreferences before, StreamPreferences? current, bool hasPrimary, bool hasAlso) =>
        KeepKeyChoice(saved, "SaveKeyForReuse", before.SaveKeyForReuse,
            current?.SaveKeyForReuse ?? (hasPrimary || before.SaveKeyForReuse))
        | KeepKeyChoice(saved, "SaveAlsoKeyForReuse", before.SaveAlsoKeyForReuse,
            current?.SaveAlsoKeyForReuse ?? (hasAlso || before.SaveAlsoKeyForReuse));

    private static bool KeepKeyChoice(JsonObject saved, string name, bool before, bool wanted)
    {
        if (before == wanted) return false;
        foreach (var key in saved.Select(p => p.Key).Where(k => k.Equals(name, StringComparison.OrdinalIgnoreCase)).ToArray())
        {
            saved.Remove(key);
        }

        saved[name] = wanted;
        return true;
    }

    private static JsonObject? ReadObject(string path)
    {
        if (!File.Exists(path)) return null;
        try
        {
            var obj = JsonNode.Parse(File.ReadAllText(path)) as JsonObject;
            _ = obj?.Count; // surfaces duplicate properties here
            return obj;
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            return null;
        }
    }

    private static byte[] Serialize(JsonObject obj) =>
        JsonSerializer.SerializeToUtf8Bytes(obj, new JsonSerializerOptions { WriteIndented = true });

    private void Write(RollbackRecord record) => WriteAtomic(RecordPath, JsonSerializer.SerializeToUtf8Bytes(record));

    private static void WriteAtomic(string path, byte[] bytes)
    {
        File.WriteAllBytes(path + ".tmp", bytes);
        File.Move(path + ".tmp", path, overwrite: true);
    }

    internal static string Hash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    internal static bool IsPlainName(string? name) => !string.IsNullOrEmpty(name) && Path.GetFileName(name) == name;

    internal static void DeleteDirectory(string path)
    {
        if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
    }
}
