namespace PulseCast.App.UI;

/// <summary>
/// Posts at most one UI callback at a time so a slow message pump cannot queue
/// unbounded work. The posted callback clears the pending flag before it runs,
/// so work that arrives during the refresh is posted again instead of dropped.
/// </summary>
internal sealed class CoalescedUiMarshal
{
    private int _pending;
    private int _postCount;

    public bool IsPending => Volatile.Read(ref _pending) != 0;

    public int PostCount => Volatile.Read(ref _postCount);

    /// <summary>
    /// Returns false when marshaling is not allowed or <paramref name="beginInvoke"/> throws.
    /// A duplicate posted while one callback is pending returns true without posting again.
    /// </summary>
    public bool TrySchedule(bool canMarshal, bool invokeRequired, Action<Action> beginInvoke, Action refresh)
    {
        if (!canMarshal)
        {
            return false;
        }

        ArgumentNullException.ThrowIfNull(beginInvoke);
        ArgumentNullException.ThrowIfNull(refresh);

        if (!invokeRequired)
        {
            refresh();
            return true;
        }

        if (Interlocked.Exchange(ref _pending, 1) != 0)
        {
            return true;
        }

        try
        {
            Interlocked.Increment(ref _postCount);
            beginInvoke(() =>
            {
                Interlocked.Exchange(ref _pending, 0);
                refresh();
            });
            return true;
        }
        catch (Exception)
        {
            Interlocked.Exchange(ref _pending, 0);
            return false;
        }
    }
}
