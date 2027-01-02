namespace PulseCast.App.Services;

/// <summary>
/// Runs remote control work on the host's UI thread. Each UI toolkit supplies its own implementation.
/// </summary>
public interface IUiThreadDispatcher
{
    /// <summary>
    /// Runs <paramref name="func"/> on the UI thread and waits a bounded time for its result.
    /// Throws <see cref="RemoteControlUnavailableException"/> when the dispatcher is detached,
    /// the UI is gone, or the UI is too busy to answer in time.
    /// </summary>
    T Invoke<T>(Func<T> func);

    /// <summary>Releases waiting callers and rejects later calls.</summary>
    void Detach();
}
