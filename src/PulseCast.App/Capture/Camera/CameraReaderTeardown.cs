namespace PulseCast.App.Capture.Camera;

/// <summary>
/// Releases a source reader only after its flush completes. If the flush times out,
/// the device is shut down to unblock it and the reader is released in the background.
/// </summary>
internal static class CameraReaderTeardown
{
    /// <returns>A task that completes when the reader has actually been released.</returns>
    public static async Task<Task> RunAsync(
        Task? flushed,
        TimeSpan timeout,
        Action shutdownDevice,
        Action release)
    {
        if (flushed is null || await CompletesWithinAsync(flushed, timeout).ConfigureAwait(false))
        {
            release();
            return Task.CompletedTask;
        }

        // Shutting the device down turns the camera off and usually ends the stuck flush.
        shutdownDevice();
        return Task.Run(async () =>
        {
            await CompletesWithinAsync(flushed, timeout).ConfigureAwait(false);
            try { release(); } catch { /* Deferred teardown is best-effort. */ }
        });
    }

    private static async Task<bool> CompletesWithinAsync(Task task, TimeSpan timeout)
    {
        try
        {
            await task.WaitAsync(timeout).ConfigureAwait(false);
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
    }
}
