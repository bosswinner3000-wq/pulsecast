using PulseCast.App.Services;
using Xunit;

namespace PulseCast.App.Tests;

public class RepublishRetryTests
{
    [Fact]
    public async Task RunAsync_ContinuesAfterAttemptFailures_UntilOneSucceeds()
    {
        var calls = 0;
        await RepublishRetry.RunAsync(
            3,
            (_, _) =>
            {
                calls++;
                if (calls < 3)
                {
                    throw new InvalidOperationException("republish " + calls);
                }

                return Task.CompletedTask;
            },
            CancellationToken.None);

        Assert.Equal(3, calls);
    }

    [Fact]
    public async Task RunAsync_Cancellation_DoesNotRunRemainingAttempts()
    {
        var calls = 0;
        using var cts = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            RepublishRetry.RunAsync(
                3,
                (_, _) =>
                {
                    calls++;
                    cts.Cancel();
                    throw new OperationCanceledException(cts.Token);
                },
                cts.Token));

        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task RunAsync_ExhaustedAttempts_ThrowsTheLastFailure()
    {
        var calls = 0;
        var ex = await Assert.ThrowsAsync<IOException>(() =>
            RepublishRetry.RunAsync(
                2,
                (_, _) =>
                {
                    calls++;
                    throw new IOException("attempt " + calls);
                },
                CancellationToken.None));

        Assert.Equal(2, calls);
        Assert.Equal("attempt 2", ex.Message);
    }
}
