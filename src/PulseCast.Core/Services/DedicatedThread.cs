namespace PulseCast.App.Services;

/// <summary>
/// Runs a loop that blocks for a whole session on its own thread. On the thread pool,
/// a few of these fill every worker on small machines and stall the capture pumps.
/// </summary>
internal static class DedicatedThread
{
    public static Task Run(Action loop) => Task.Factory.StartNew(
        loop,
        CancellationToken.None,
        TaskCreationOptions.LongRunning,
        TaskScheduler.Default);
}
