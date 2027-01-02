namespace PulseCast.App.Services;

/// <summary>
/// Reconnect attempts after a transient RTMP disconnect. A failed attempt does not
/// cancel the ones still remaining. Cancellation does.
/// </summary>
public static class RepublishRetry
{
    /// <summary>
    /// With the default 2 s backoff the waits alone add up to 100 s, so a 60 s outage
    /// can recover even when every refused connection fails at once.
    /// </summary>
    public const int DefaultMaxAttempts = 12;

    /// <summary>A publisher that stays up this long gets a fresh set of attempts.</summary>
    internal static readonly TimeSpan StableAfter = TimeSpan.FromSeconds(60);

    /// <summary>Wait before attempt <paramref name="attempt"/> (from 1): 1x, 2x, 3x, 4x, then 5x the backoff.</summary>
    internal static TimeSpan DelayBefore(int attempt, TimeSpan backoff)
        => backoff <= TimeSpan.Zero ? TimeSpan.Zero : backoff * Math.Clamp(attempt, 1, 5);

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
