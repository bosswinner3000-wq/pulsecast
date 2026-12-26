namespace PulseCast.App.Services;

/// <summary>
/// Reconnect attempts after a transient RTMP disconnect. A failed attempt does not
/// cancel the ones still remaining. Cancellation does.
/// </summary>
public static class RepublishRetry
{
    public static async Task RunAsync(
        int maxAttempts,
        Func<int, CancellationToken, Task> attempt,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(attempt);
        var budget = Math.Max(0, maxAttempts);
        Exception? last = null;
        for (var index = 1; index <= budget; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await attempt(index, cancellationToken).ConfigureAwait(false);
                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                last = ex;
            }
        }

        if (last is not null)
        {
            throw last;
        }

        throw new InvalidOperationException("Republish was not attempted.");
    }
}
