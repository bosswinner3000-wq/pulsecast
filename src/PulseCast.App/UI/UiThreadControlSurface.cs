using System.Windows.Forms;
using PulseCast.App.Capture;
using PulseCast.App.Services;

namespace PulseCast.App.UI;

/// <summary>
/// Runs every remote control call on the WinForms UI thread. Calls are posted with
/// <see cref="Control.BeginInvoke(Delegate)"/> and the caller waits until the UI runs them,
/// the remote is detached, or the wait times out. Detaching releases waiters, so stopping
/// the listener from the UI thread cannot deadlock.
/// </summary>
internal sealed class UiThreadControlSurface : ILocalControlSurface
{
    public static readonly TimeSpan DefaultWait = TimeSpan.FromSeconds(4);

    private readonly Control _owner;
    private readonly ILocalControlSurface _inner;
    private readonly int _uiThreadId;
    private readonly TimeSpan _wait;
    private readonly CancellationTokenSource _detached = new();

    public UiThreadControlSurface(Control owner, ILocalControlSurface inner, TimeSpan? wait = null)
    {
        _owner = owner ?? throw new ArgumentNullException(nameof(owner));
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _uiThreadId = Environment.CurrentManagedThreadId;
        _wait = wait ?? DefaultWait;
    }

    public void Detach() => _detached.Cancel();

    public void GoLive() => Run(_inner.GoLive);

    public void Stop() => Run(_inner.Stop);

    public void ToggleMute() => Run(_inner.ToggleMute);

    public void SwitchLayout() => Run(_inner.SwitchLayout);

    public void SaveReplay() => Run(_inner.SaveReplay);

    public void Take() => Run(_inner.Take);

    public void SetMicrophoneMuted(bool muted) => Run(() => _inner.SetMicrophoneMuted(muted));

    public void SetDesktopAudioMuted(bool muted) => Run(() => _inner.SetDesktopAudioMuted(muted));

    public void ApplyLayout(NamedLayoutKind kind) => Run(() => _inner.ApplyLayout(kind));

    public void SetPrivacyOff(bool privacyOff) => Run(() => _inner.SetPrivacyOff(privacyOff));

    public RemoteSessionStatus SnapshotStatus() => Invoke(_inner.SnapshotStatus);

    private void Run(Action action) => Invoke(() =>
    {
        action();
        return true;
    });

    private T Invoke<T>(Func<T> func)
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
        try
        {
            _owner.BeginInvoke(() =>
            {
                if (completion.Task.IsCompleted)
                {
                    return;
                }

                if (detached.IsCancellationRequested || _owner.IsDisposed || _owner.Disposing)
                {
                    completion.TrySetException(new RemoteControlUnavailableException("Remote is stopped."));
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

        try
        {
            if (!completion.Task.Wait(_wait, detached))
            {
                Abandon(completion);
                throw new RemoteControlUnavailableException("PulseCast is busy. Try again.");
            }
        }
        catch (OperationCanceledException) when (detached.IsCancellationRequested)
        {
            Abandon(completion);
            throw new RemoteControlUnavailableException("Remote is stopped.");
        }
        catch (AggregateException)
        {
            // Rethrow the original exception below.
        }

        return completion.Task.GetAwaiter().GetResult();
    }

    private static void Abandon<T>(TaskCompletionSource<T> completion)
    {
        completion.TrySetCanceled();
        _ = completion.Task.Exception;
    }
}
