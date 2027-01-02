namespace PulseCast.App.Services;

/// <summary>
/// Chooses where <c>pulsecast.json</c> and saved-key ciphertext live.
/// Dev builds and tests keep them beside the executable. Installed builds, marked by
/// <see cref="InstalledMarkerFileName"/>, use a per-user folder that updates do not replace.
/// </summary>
internal static class AppDataPaths
{
    internal const string InstalledMarkerFileName = "pulsecast.installed";
    internal const string ConfigFileName = "pulsecast.json";
    internal const string LayoutsFileName = "pulsecast-layouts.json";

    private static readonly string[] MigratedFiles =
    [
        ConfigFileName,
        LayoutsFileName,
        StreamKeyStore.FileName(StreamKeySlot.Primary),
        StreamKeyStore.FileName(StreamKeySlot.Also),
        StreamKeyBinding.FileName(StreamKeySlot.Primary),
        StreamKeyBinding.FileName(StreamKeySlot.Also)
    ];

    private static string _dataDirectory = AppContext.BaseDirectory;

    internal static string DataDirectory => Volatile.Read(ref _dataDirectory);

    internal static void UseDirectoryForTests(string directory) => Volatile.Write(ref _dataDirectory, directory);

    internal static string InstalledDataDirectory(string localAppData) =>
        Path.Combine(localAppData, "PulseCast", "data");

    /// <summary>
    /// Called once at startup, before any settings are read. Returns false when an installed
    /// build cannot prepare its data folder; the app must then exit.
    /// </summary>
    internal static bool Initialize()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var installed = string.IsNullOrWhiteSpace(localAppData) ? null : InstalledDataDirectory(localAppData);
        var resolved = Resolve(AppContext.BaseDirectory, installed);
        if (resolved is null)
        {
            return false;
        }

        Volatile.Write(ref _dataDirectory, resolved);
        return true;
    }

    /// <summary>
    /// Returns null when an installed build cannot prepare its data folder. Falling back to the
    /// executable folder would let this session save changes that later launches never read.
    /// </summary>
    internal static string? Resolve(string appDirectory, string? installedDataDirectory)
    {
        if (!File.Exists(Path.Combine(appDirectory, InstalledMarkerFileName)))
        {
            return appDirectory;
        }

        if (installedDataDirectory is null)
        {
            return null;
        }

        for (var attempt = 0; attempt < 3; attempt++)
        {
            if (attempt > 0)
            {
                Thread.Sleep(200);
            }

            if (TryMigrate(appDirectory, installedDataDirectory))
            {
                return installedDataDirectory;
            }
        }

        return null;
    }

    /// <summary>
    /// Creates the installed data folder with a copy of any settings and key ciphertext found
    /// beside the executable. Files are copied byte for byte, so an unreadable config stays
    /// unreadable. The folder appears in one move: an existing folder is never changed, which
    /// also keeps a key the user later deletes from coming back. Originals are left in place.
    /// </summary>
    internal static bool TryMigrate(string legacyDirectory, string dataDirectory)
    {
        string? staging = null;
        try
        {
            if (Directory.Exists(dataDirectory))
            {
                return true;
            }

            staging = $"{dataDirectory}.migrating-{Guid.NewGuid():N}";
            Directory.CreateDirectory(staging);
            foreach (var name in MigratedFiles)
            {
                var source = Path.Combine(legacyDirectory, name);
                if (Exists(source))
                {
                    File.WriteAllBytes(Path.Combine(staging, name), File.ReadAllBytes(source));
                }
            }

            Directory.Move(staging, dataDirectory);
            staging = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Another instance may have finished the same migration first.
            return Directory.Exists(dataDirectory);
        }
        finally
        {
            if (staging is not null)
            {
                try { Directory.Delete(staging, recursive: true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    // File.Exists hides access errors, which would silently drop a file from the migration.
    private static bool Exists(string path)
    {
        try
        {
            return (File.GetAttributes(path) & FileAttributes.Directory) == 0;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }
    }
}
