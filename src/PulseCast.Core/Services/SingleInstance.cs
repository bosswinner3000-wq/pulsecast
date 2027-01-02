using System.Security.Cryptography;
using System.Text;

namespace PulseCast.App.Services;

/// <summary>
/// Lets one copy of the app at a time use a settings folder. A second copy holding stale
/// settings could delete a stream key the first copy saved. Acquire and dispose on the same thread.
/// </summary>
internal sealed class SingleInstance : IDisposable
{
    /// <summary>Gives a copy that is still closing time to finish before a new launch gives up.</summary>
    internal static readonly TimeSpan RelaunchWait = TimeSpan.FromSeconds(5);

    internal const string AlreadyOpenMessage =
        "PulseCast is already open. Switch to the open window, or close it and try again.";

    private Mutex? _mutex;

    private SingleInstance(Mutex mutex) => _mutex = mutex;

    /// <summary>The folder <see cref="AppDataPaths.Initialize"/> will use, found without creating it.</summary>
    internal static string DataDirectoryFor(string appDirectory, string? localAppData) =>
        !string.IsNullOrWhiteSpace(localAppData)
        && File.Exists(Path.Combine(appDirectory, AppDataPaths.InstalledMarkerFileName))
            ? AppDataPaths.InstalledDataDirectory(localAppData)
            : appDirectory;

    /// <summary>Returns null when another copy still holds this folder after <paramref name="wait"/>.</summary>
    internal static SingleInstance? TryAcquire(string dataDirectory, TimeSpan wait)
    {
        var normalized = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dataDirectory)).ToUpperInvariant();
        var name = @"Global\PulseCast-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)));
        Mutex mutex;
        try
        {
            mutex = new Mutex(false, name);
        }
        catch (UnauthorizedAccessException)
        {
            return null; // held by a copy running with other rights, such as administrator
        }

        bool owned;
        try
        {
            owned = mutex.WaitOne(wait);
        }
        catch (AbandonedMutexException)
        {
            owned = true; // the earlier copy ended without releasing it
        }

        if (owned) return new SingleInstance(mutex);
        mutex.Dispose();
        return null;
    }

    public void Dispose()
    {
        if (_mutex is null) return;
        _mutex.ReleaseMutex();
        _mutex.Dispose();
        _mutex = null;
    }
}
