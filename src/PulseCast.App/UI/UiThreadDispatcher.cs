using System.Windows.Forms;
using PulseCast.App.Services;

namespace PulseCast.App.UI;

/// <summary>
/// Runs remote control work on the WinForms UI thread. Work is posted with
/// <see cref="Control.BeginInvoke(Delegate)"/> and the caller waits until the UI runs it,
/// the remote is detached, or the wait times out. Detaching releases waiters, so stopping
/// the listener from the UI thread cannot deadlock.
/// </summary>
internal sealed class UiThreadDispatcher : IUiThreadDispatcher
{
    public static readonly TimeSpan DefaultWait = TimeSpan.FromSeconds(4);
    public static readonly TimeSpan DefaultStartedGrace = TimeSpan.FromSeconds(2);
    public const string StillWorkingMessage = "PulseCast is still working on that. Check the status before trying again.";

    private const int Queued = 0;
    private const int Running = 1;
    private const int Abandoned = 2;

    private readonly Control _owner;
    private readonly int _uiThreadId;
    private readonly TimeSpan _wait;
    private readonly TimeSpan _startedGrace;
    private readonly CancellationTokenSource _detached = new();
    private int _waiting;

    /// <param name="startedGrace">Extra time for work that already started. Defaults to 2 seconds.</param>
    public UiThreadDispatcher(Control owner, TimeSpan? wait = null, TimeSpan? startedGrace = null)
    {
        _startedGrace = startedGrace ?? DefaultStartedGrace;
        _owner = owner ?? throw new ArgumentNullException(nameof(owner));
        _uiThreadId = Environment.CurrentManagedThreadId;
        _wait = wait ?? DefaultWait;
    }

    internal int WaitingCount => Volatile.Read(ref _waiting);

    public void Detach() => _detached.Cancel();

    public T Invoke<T>(Func<T> func)
    {
        var detached = _detached.Token;
        if (detached.IsCancellationRequested || _owner.IsDisposed || _owner.Disposing)
        {
            throw new RemoteControlUnavailableException("Remote is stopped.");
        }

        if (Environment.CurrentManagedThreadId == _uiThreadId)
        {
            return func();
        }

        if (!_owner.IsHandleCreated)
        {
            throw new RemoteControlUnavailableException("Remote is stopped.");
        }

        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var state = new int[1];
        try
        {
            _owner.BeginInvoke(() =>
            {
                if (detached.IsCancellationRequested || _owner.IsDisposed || _owner.Disposing)
                {
                    completion.TrySetException(new RemoteControlUnavailableException("Remote is stopped."));
                    return;
                }

                if (Interlocked.CompareExchange(ref state[0], Running, Queued) != Queued)
                {
                    return;
                }

                try
                {
                    completion.TrySetResult(func());
                }
                catch (Exception ex)
                {
                    completion.TrySetException(ex);
                }
            });
        }
        catch (InvalidOperationException)
        {
            throw new RemoteControlUnavailableException("Remote is stopped.");
        }

        Interlocked.Increment(ref _waiting);
        try
        {
            if (!completion.Task.Wait(_wait, detached))
            {
                if (Interlocked.CompareExchange(ref state[0], Abandoned, Queued) == Queued)
                {
                    Abandon(completion);
                    throw new RemoteControlUnavailableException("PulseCast is busy. Try again.");
                }

                // The work already started. Give it a bounded grace period to report its
                // real outcome, then release the caller so it cannot hold a connection forever.
                if (!completion.Task.Wait(_startedGrace, detached))
                {
                    Abandon(completion);
                    throw new RemoteControlUnavailableException(StillWorkingMessage);
                }
            }
        }
        catch (OperationCanceledException) when (detached.IsCancellationRequested)
        {
            Interlocked.CompareExchange(ref state[0], Abandoned, Queued);
            Abandon(completion);
            throw new RemoteControlUnavailableException("Remote is stopped.");
        }
        catch (AggregateException)
        {
            // Rethrow the original exception below.
        }
        finally
        {
            Interlocked.Decrement(ref _waiting);
        }

        return completion.Task.GetAwaiter().GetResult();
    }

    private static void Abandon<T>(TaskCompletionSource<T> completion)
    {
        completion.TrySetCanceled();
        _ = completion.Task.Exception;
    }
}
